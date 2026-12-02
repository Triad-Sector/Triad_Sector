using System;
using System.Linq;
using Content.Client.Guidebook.RichText;
using Content.Client.UserInterface.ControlExtensions;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Input;
using Robust.Shared.Maths;

namespace Content.Client._Triad.Drydock.Admin;

// Reference from TextLinkTag (guidebook): a label that hands its link to the nearest ILinkClickHandler
internal sealed class DrydockLinkLabel : Label
{
    private static readonly Color LinkColor = Color.CornflowerBlue;
    private static readonly Color HoverColor = Color.LightSkyBlue;

    public DrydockLinkLabel(string text, string link)
    {
        Text = text;
        MouseFilter = MouseFilterMode.Stop;
        DefaultCursorShape = CursorShape.Hand;
        FontColorOverride = LinkColor;

        OnMouseEntered += _ => FontColorOverride = HoverColor;
        OnMouseExited += _ => FontColorOverride = LinkColor;
        OnKeyBindDown += args =>
        {
            if (args.Function == EngineKeyFunctions.UIClick && this.TryGetParentHandler<ILinkClickHandler>(out var handler))
                handler.HandleClick(link);
        };
    }
}

/// <summary>
/// A line of text and links that wraps word by word. Rich text measures an inline link as one
/// character but draws it a line taller, so a wrapped row with links overlaps the next; separate
/// controls in a wrap container measure what they draw.
/// </summary>
internal sealed class DrydockLine
{
    public readonly WrapContainer Control = new() { HorizontalExpand = true };

    private readonly Font? _bold;

    public DrydockLine(Font? bold = null)
    {
        _bold = bold;
    }

    public DrydockLine Text(string text, Color? colour = null, bool bold = false, Font? font = null)
    {
        var i = 0;
        while (i < text.Length)
        {
            var j = i;
            while (j < text.Length && text[j] != ' ')
                j++;
            while (j < text.Length && text[j] == ' ')
                j++;

            Control.AddChild(new Label
            {
                Text = text.Substring(i, j - i),
                FontColorOverride = colour,
                FontOverride = bold ? _bold : font,
            });
            i = j;
        }

        return this;
    }

    public DrydockLine Link(string text, string link)
    {
        Control.AddChild(new DrydockLinkLabel(text, link));
        return this;
    }
}

/// <summary>Passes link clicks to a window whose contents were popped out of it.</summary>
internal sealed class DrydockLinkRelay : BoxContainer, ILinkClickHandler
{
    private readonly ILinkClickHandler _target;

    public DrydockLinkRelay(ILinkClickHandler target)
    {
        _target = target;
        Orientation = LayoutOrientation.Vertical;
        HorizontalExpand = true;
        VerticalExpand = true;
    }

    public void HandleClick(string link) => _target.HandleClick(link);
}

// Reference from AdminLogsEui.PopOut: moves a window's contents into an OS window of their own
internal sealed class DrydockPopOut
{
    private readonly BaseWindow _window;
    private readonly Control _content;
    private readonly ILinkClickHandler _links;
    private readonly Action _closed;

    private IClydeWindow? _os;
    private WindowRoot? _root;

    public bool Active => _os != null;

    /// <param name="closed">Run when the view closes for good: the window, or the OS window it popped out to.</param>
    public DrydockPopOut(BaseWindow window, Control content, ILinkClickHandler links, Action closed)
    {
        _window = window;
        _content = content;
        _links = links;
        _closed = closed;

        _window.OnClose += () =>
        {
            if (!Active)
                _closed();
        };
    }

    public void PopOut(string title)
    {
        if (_os != null)
            return;

        var clyde = IoCManager.Resolve<IClyde>();
        var size = _window.Size * _window.UIScale;
        _os = clyde.CreateWindow(new WindowCreateParameters
        {
            Maximized = false,
            Title = title,
            Monitor = clyde.EnumerateMonitors().First(),
            Width = Math.Max(480, (int) size.X),
            Height = Math.Max(320, (int) size.Y),
        });
        _os.DisposeOnClose = true;
        _os.RequestClosed += _ =>
        {
            _os = null;
            _root = null;
            _closed();
        };

        _content.Orphan();
        var relay = new DrydockLinkRelay(_links);
        relay.AddChild(_content);
        _root = IoCManager.Resolve<IUserInterfaceManager>().CreateWindowRoot(_os);
        _root.AddChild(relay);

        _window.Close();
    }

    public void SetTitle(string title)
    {
        if (_os != null)
            _os.Title = title;
    }

    public void Focus()
    {
        if (_os == null)
            _window.MoveToFront();
    }

    /// <summary>Closes whichever the view is in, without running <c>closed</c> for the OS window.</summary>
    public void Close()
    {
        if (_os is not { } os)
        {
            _window.Close();
            return;
        }

        _os = null;
        _root?.Dispose();
        _root = null;
        os.Dispose();
    }
}
