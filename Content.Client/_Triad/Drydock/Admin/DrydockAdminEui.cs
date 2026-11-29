using System;
using System.Collections.Generic;
using System.Linq;
using Content.Client.Eui;
using Content.Shared._Triad.Drydock.Admin;
using Content.Shared.Eui;
using JetBrains.Annotations;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._Triad.Drydock.Admin;

/// <summary>
/// The timeline window and every ship and player window opened from its links, one per ship or
/// player like View Variables. A link to one already open brings it to the front.
/// </summary>
[UsedImplicitly]
public sealed class DrydockAdminEui : BaseEui
{
    private DrydockAdminWindow? _window;
    // Reference from ClientViewVariablesManager one window per object, kept in a dictionary
    private readonly Dictionary<Guid, DrydockShipWindow> _ships = new();
    private readonly Dictionary<Guid, DrydockPlayerWindow> _playerWindows = new();

    /// <summary>The window that sent the last action, which is where its outcome is shown.</summary>
    private IDrydockAdminView? _lastSender;

    private bool _closing;

    public override void Opened()
    {
        _window = new DrydockAdminWindow(this);
        _window.ViewClosed += () =>
        {
            if (!_closing)
                SendMessage(new CloseEuiMessage());
        };
        _window.OpenCentered();
    }

    public override void Closed()
    {
        _closing = true;
        foreach (var ship in _ships.Values.ToList())
            ship.CloseView();
        foreach (var player in _playerWindows.Values.ToList())
            player.CloseView();
        _window?.CloseView();
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is DrydockAdminEuiState s)
            _window?.UpdateState(s);
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        switch (msg)
        {
            case DrydockAdminShipViewMessage ship:
                if (_ships.TryGetValue(ship.ShipGuid, out var shipWindow))
                    shipWindow.UpdateView(ship.View);
                break;

            case DrydockAdminPlayerViewMessage player:
                if (_playerWindows.TryGetValue(player.View.UserId, out var playerWindow))
                    playerWindow.UpdateView(player.View);
                break;

            case DrydockAdminNoticeMessage notice:
                (_lastSender ?? _window)?.ShowNotice(notice.Notice);
                break;
        }
    }

    public void Send(EuiMessageBase msg) => SendMessage(msg);

    /// <summary>Sends an action and remembers which window asked, for its notice.</summary>
    public void Act(IDrydockAdminView sender, EuiMessageBase msg)
    {
        _lastSender = sender;
        SendMessage(msg);
    }

    /// <summary>Opens what a link names: <c>ship:</c>, <c>player:</c> or <c>berth:owner:id</c>.</summary>
    public void FollowLink(string link)
    {
        var parts = link.Split(':');
        switch (parts[0])
        {
            case "ship" when parts.Length == 2 && Guid.TryParse(parts[1], out var ship):
                OpenShip(ship);
                break;
            case "player" when parts.Length == 2 && Guid.TryParse(parts[1], out var player):
                OpenPlayer(player, null);
                break;
            case "berth" when parts.Length == 3 && Guid.TryParse(parts[1], out var owner) && int.TryParse(parts[2], out var berth):
                OpenPlayer(owner, berth);
                break;
        }
    }

    public void OpenShip(Guid shipGuid)
    {
        if (_ships.TryGetValue(shipGuid, out var open))
        {
            open.FocusView();
            return;
        }

        var window = new DrydockShipWindow(this, shipGuid);
        _ships[shipGuid] = window;
        window.ViewClosed += () =>
        {
            _ships.Remove(shipGuid);
            if (_lastSender == window)
                _lastSender = null;
            if (!_closing)
                SendMessage(new DrydockAdminCloseViewMessage { ShipGuid = shipGuid });
        };
        Place(window);
        SendMessage(new DrydockAdminOpenShipMessage { ShipGuid = shipGuid });
    }

    public void OpenPlayer(Guid userId, int? berth)
    {
        if (_playerWindows.TryGetValue(userId, out var open))
        {
            open.FocusView();
            if (berth == null)
                return;
        }
        else
        {
            var window = new DrydockPlayerWindow(this, userId);
            _playerWindows[userId] = window;
            window.ViewClosed += () =>
            {
                _playerWindows.Remove(userId);
                if (_lastSender == window)
                    _lastSender = null;
                if (!_closing)
                    SendMessage(new DrydockAdminCloseViewMessage { UserId = userId });
            };
            Place(window);
        }

        SendMessage(new DrydockAdminOpenPlayerMessage { UserId = userId, Berth = berth });
    }

    /// <summary>Opens a window a step down and right of the last, so a new one never hides the one it came from.</summary>
    private void Place(BaseWindow window)
    {
        var step = 0.02f * ((_ships.Count + _playerWindows.Count - 1) % 8);
        window.OpenCenteredAt(new System.Numerics.Vector2(0.5f + step, 0.5f + step));
    }
}

/// <summary>A drydock admin window that can show the outcome of an action it sent.</summary>
public interface IDrydockAdminView
{
    void ShowNotice(string notice);
}
