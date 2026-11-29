using System;
using System.Collections.Generic;
using System.Linq;
using Content.Client._NF.Shipyard.UI;
using Content.Client._Triad.Shipyard.UI;
using Content.Client.Guidebook.RichText;
using Content.Shared._NF.Bank;
using Content.Shared._NF.Shipyard.BUI;
using Content.Shared._Triad.Drydock;
using Content.Shared._Triad.Drydock.Admin;
using Content.Shared._Triad.ShipSize;
using Content.Shared.Eui;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.Client._Triad.Drydock.Admin;

/// <summary>
/// What the three drydock admin windows draw alike: links, timeline rows, berth rows and the
/// greyed-button look. Strings use interpolation, never string.Format, which fails ILVerify in a
/// Release client.
/// </summary>
internal static class DrydockAdminUi
{
    public static readonly Color Dim = Color.FromHex("#8d8d8d");
    public static readonly Color Online = Color.FromHex("#6fcf6f");
    public static readonly Color Out = Color.FromHex("#d9d941");
    public static readonly Color Sold = Color.FromHex("#ff8080");
    public static readonly Color Destroyed = Color.FromHex("#8b3a3a");
    public static readonly Color Abandoned = Color.FromHex("#a08c72");

    public const string StripesTexture = "/Textures/_Triad/Interface/drydock_caution_stripes.png";
    public static readonly Color StripesTint = DrydockText.Warning.WithAlpha(0.22f);

    /// <summary>The default rich text tags plus the link tag.</summary>
    public static readonly Type[] LinkTags =
    {
        typeof(BoldItalicTag), typeof(BoldTag), typeof(BulletTag), typeof(ColorTag),
        typeof(HeadingTag), typeof(ItalicTag), typeof(FontTag), typeof(TextLinkTag),
    };

    public static string ShipLink(Guid ship) => $"ship:{ship}";
    public static string PlayerLink(Guid user) => $"player:{user}";
    public static string BerthLink(Guid owner, int berth) => $"berth:{owner}:{berth}";

    // Taken from TextLinkTag (guidebook): [textlink="text" link="..."]

    public static void AddLink(this FormattedMessage msg, string text, string link)
    {
        msg.PushTag(new MarkupNode("textlink", new MarkupParameter(text),
            new Dictionary<string, MarkupParameter> { ["link"] = new MarkupParameter(link) }), selfClosing: true);
    }

    public static string Short(Guid id) => id.ToString("N")[..8];

    public static StyleBoxFlat RowBox(bool selected) => new()
    {
        BackgroundColor = Color.FromHex("#1e2428"),
        BorderColor = selected ? DrydockText.SelectedBorder : DrydockText.RowBlack,
        BorderThickness = new Thickness(2),
    };

    /// <summary>
    /// A greyed button as the drydock draws it: clear, a thin border and dim text. Nano's own
    /// disabled look vanishes against these panels.
    /// </summary>
    private static readonly StyleBoxFlat DisabledButtonBox = CreateDisabledButtonBox();
    private static readonly Color DisabledButtonText = Color.FromHex("#6a6a6a");

    private static StyleBoxFlat CreateDisabledButtonBox()
    {
        var box = new StyleBoxFlat
        {
            BackgroundColor = Color.Transparent,
            BorderColor = Color.FromHex("#3a3a3e"),
            BorderThickness = new Thickness(1),
        };
        box.SetContentMarginOverride(StyleBox.Margin.Vertical, 2);
        box.SetContentMarginOverride(StyleBox.Margin.Horizontal, 8);
        box.SetPadding(StyleBox.Margin.Left, 1);
        box.SetPadding(StyleBox.Margin.Right, 2);
        return box;
    }

    public static void SetEnabled(Button button, bool enabled)
    {
        button.Disabled = !enabled;
        button.StyleBoxOverride = enabled ? null : DisabledButtonBox;
        button.ModulateSelfOverride = enabled ? null : Color.White;
        button.Label.FontColorOverride = enabled ? null : DisabledButtonText;
    }

    /// <summary>A ship's status: the state, the berth when it holds one, then the state's own figure.</summary>
    public static (string Text, Color? Colour) Status(DrydockAdminShipDto ship)
    {
        var parts = new List<string> { Loc.GetString($"drydock-admin-chip-{ship.State}") };
        if (ship.BerthId is { } berth)
            parts.Add(Loc.GetString("drydock-admin-status-berth", ("berth", berth)));

        Color? colour = null;
        switch (ship.State)
        {
            case "CheckedOut":
                if (ship.CheckedOutRoundId is { } round)
                    parts.Add(Loc.GetString("drydock-admin-status-round", ("round", round)));
                colour = Out;
                break;
            case "InEscrow":
                parts.Add(ExpiresIn(ship.EscrowExpiresAt));
                colour = DrydockText.Warning;
                break;
            case "Impounded":
                parts.Add(BankSystemExtensions.ToSpesoString(ship.ImpoundFee));
                if (!ship.ImpoundRedeemable)
                    parts.Add(Loc.GetString("drydock-admin-status-locked"));
                colour = DrydockText.Impound;
                break;
            case "Sold":
                if (ship.LastSalePrice is { } price)
                    parts.Add(BankSystemExtensions.ToSpesoString(price));
                colour = Sold;
                break;
            case "Destroyed":
                colour = Destroyed;
                break;
            case "Abandoned":
                colour = Abandoned;
                break;
        }

        return (string.Join(", ", parts), colour);
    }

    private static string ExpiresIn(DateTime? expires)
    {
        if (expires is not { } at || at <= DateTime.UtcNow)
            return Loc.GetString("drydock-admin-status-expired");

        return Loc.GetString("drydock-admin-status-expires", ("minutes", (int) Math.Ceiling((at - DateTime.UtcNow).TotalMinutes)));
    }

    public static string CharacterName(IReadOnlyList<DrydockAdminCharacterDto> characters, int? slot)
    {
        if (slot == null)
            return Loc.GetString("drydock-admin-character-shared");

        return characters.FirstOrDefault(c => c.Slot == slot)?.Name
               ?? Loc.GetString("drydock-admin-character-deleted", ("slot", slot.Value));
    }

    // ---------------------------------------------------------------- Timeline

    public enum TimelineContext
    {
        /// <summary>Every player: each row names its ship and the ship's owner.</summary>
        Main,

        /// <summary>One ship: the ship goes without saying, berths switch to the Berths tab.</summary>
        Ship,

        /// <summary>One player: each row names its ship, the owner goes without saying.</summary>
        Player,
    }

    /// <summary>The words a row is searched by in the ship and player windows.</summary>
    public static string SearchText(DrydockAdminAuditDto e)
    {
        // An explicit array: the params-span overload trips the client sandbox's IL check.
        return string.Join(' ', new string?[]
        {
            Loc.GetString($"drydock-admin-action-{e.Action}"),
            e.ShipName, e.ActorName, e.SubjectName, e.OwnerName, e.Reason, CharacterText(e),
            e.BerthId is { } b ? $"#{b}" : null,
            e.RoundId is { } r ? $"round {r}" : null,
        });
    }

    public static void BuildTimeline(Container container, IEnumerable<DrydockAdminAuditDto> entries, TimelineContext context, Font small, Font bold)
    {
        container.RemoveAllChildren();

        var today = DateTime.UtcNow.Date;
        var markedToday = false;

        foreach (var entry in entries)
        {
            string stamp;
            if (entry.At.Date != today)
                stamp = $"{entry.At:yyyy-MM-dd HH:mm}";
            else if (markedToday)
                stamp = $"{entry.At:HH:mm}";
            else
            {
                stamp = Loc.GetString("drydock-admin-timeline-today", ("time", $"{entry.At:HH:mm}"));
                markedToday = true;
            }

            var when = new Label
            {
                Text = stamp,
                FontOverride = small,
                FontColorOverride = Dim,
                MinWidth = 120,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = Control.VAlignment.Top,
            };

            var line = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Horizontal,
                HorizontalExpand = true,
                Margin = new Thickness(0, 4),
            };
            line.AddChild(when);
            line.AddChild(TimelineLine(entry, context, bold).Control);

            var rule = new PanelContainer { PanelOverride = TimelineRule(), HorizontalExpand = true };
            rule.AddChild(line);
            if (entry.Action == "AccessRefused")
                rule.ToolTip = Loc.GetString("drydock-admin-refused-tooltip");

            container.AddChild(rule);
        }
    }

    private static DrydockLine TimelineLine(DrydockAdminAuditDto entry, TimelineContext context, Font bold)
    {
        var line = new DrydockLine(bold);

        if (context != TimelineContext.Ship && entry.ShipName != null)
        {
            if (entry.ShipGuid is { } ship)
                line.Link(entry.ShipName, ShipLink(ship));
            else
                line.Text(entry.ShipName);

            if (CharacterText(entry) is { } character)
            {
                line.Text(" (");
                if (entry.OwnerUserId is { } characterOwner)
                    line.Link(character, PlayerLink(characterOwner));
                else
                    line.Text(character);
                line.Text(")");
            }

            line.Text(" · ");
        }

        line.Text(Loc.GetString($"drydock-admin-action-{entry.Action}") + " ",
            entry.Action == "AccessRefused" ? Sold : null, bold: true);

        if (entry.ActorUserId is { } actor)
            line.Link(entry.ActorName ?? Short(actor), PlayerLink(actor));
        else
            line.Text(Loc.GetString("drydock-admin-timeline-system"));

        if (entry.SubjectUserId is { } subject && subject != entry.ActorUserId)
        {
            line.Text(" → ");
            line.Link(entry.SubjectName ?? Short(subject), PlayerLink(subject));
        }

        if (context == TimelineContext.Main && entry.OwnerUserId is { } owner
            && owner != entry.ActorUserId && owner != entry.SubjectUserId)
        {
            line.Text($" {Loc.GetString("drydock-admin-timeline-of")} ");
            line.Link(entry.OwnerName ?? Short(owner), PlayerLink(owner));
        }

        if (entry.BerthId is { } berth)
        {
            line.Text(" · ");
            if (context == TimelineContext.Ship)
                line.Link($"#{berth}", "tab:berths");
            else if (entry.OwnerUserId is { } berthOwner)
                line.Link($"#{berth}", BerthLink(berthOwner, berth));
            else
                line.Text($"#{berth}");
        }

        if (entry.Revision is { } rev)
            line.Text($" · {Loc.GetString("drydock-admin-timeline-revision", ("revision", rev))}", DrydockText.Dim);
        if (entry.RoundId is { } round)
            line.Text($" · {Loc.GetString("drydock-admin-status-round", ("round", round))}", DrydockText.Dim);
        if (!string.IsNullOrEmpty(entry.Reason))
            line.Text(entry.Action == "Note" ? $" · \"{entry.Reason}\"" : $" · {entry.Reason}", DrydockText.Dim);

        return line;
    }

    private static StyleBoxFlat TimelineRule() => new()
    {
        BackgroundColor = Color.Transparent,
        BorderColor = Color.FromHex("#26262a"),
        BorderThickness = new Thickness(0, 0, 0, 1),
    };

    /// <summary>The ship's character now, or null when the ship has no record any more.</summary>
    public static string? CharacterText(DrydockAdminAuditDto e)
    {
        if (!e.HasCharacter)
            return null;

        if (e.CharacterSlot is not { } slot)
            return Loc.GetString("drydock-admin-character-shared");

        return e.CharacterName ?? Loc.GetString("drydock-admin-character-deleted", ("slot", slot));
    }

    // ---------------------------------------------------------------- Berths

    /// <summary>
    /// The owner's berths, drawn by the row the player's console uses. With a ship, the menus act on
    /// it, its berth is outlined, and a berth holding another character's ship is faded. Without
    /// one, the menus only delete.
    /// </summary>
    public static void BuildBerths(
        Container container,
        IReadOnlyList<DrydockAdminBerthDto> berths,
        DrydockAdminShipDto? ship,
        int? highlight,
        StyleBoxTexture stripes,
        Action<EuiMessageBase> act,
        Func<string?> reason)
    {
        container.RemoveAllChildren();

        foreach (var berth in berths)
        {
            var info = new DrydockBerthInfo(
                berth.BerthId,
                berth.MaxSizeClass,
                sellValue: 0,
                upgradePrice: null,
                upgradeClass: null,
                occupantShipId: berth.OccupantShipGuid,
                occupantName: berth.OccupantName,
                occupantSizeClass: berth.OccupantSizeClass,
                occupantState: berth.OccupantState,
                occupantSellPrice: null,
                occupantTransferId: null,
                occupantOfferedTo: null,
                occupantOfferSecondsLeft: null);

            var row = new DrydockBerthRow(info, canRetrieve: false) { Margin = new Thickness(0, 0, 0, 3) };
            row.OccupantLabel.SetMessage(Occupant(berth, ship), LinkTags);

            if (berth.OccupantState == "InEscrow")
            {
                var panel = new PanelContainer { PanelOverride = stripes };
                row.AddChild(panel);
                panel.SetPositionFirst();
            }

            var empty = berth.OccupantShipGuid == null;
            var id = berth.BerthId;
            var items = new List<DrydockMenuButton.Item>();

            if (ship != null)
            {
                var fits = ShipSizeRules.Fits(ship.SizeClass, berth.MaxSizeClass);
                var shipGuid = ship.ShipGuid;
                items.Add(new(Loc.GetString("drydock-admin-berth-restore-here"),
                    BerthReason(empty, fits),
                    empty && fits && ship.State is not ("Stored" or "InEscrow" or "Sold"),
                    () => act(new DrydockAdminRestoreMessage { ShipGuid = shipGuid, BerthId = id, Reason = reason() })));
                items.Add(new(Loc.GetString("drydock-admin-berth-move-here"),
                    BerthReason(empty, fits),
                    empty && fits && ship.State == "Stored",
                    () => act(new DrydockAdminMoveMessage { ShipGuid = shipGuid, BerthId = id, Reason = reason() })));
            }

            items.Add(new(Loc.GetString("drydock-admin-berth-delete"),
                empty ? null : Loc.GetString("drydock-admin-berth-occupied"),
                empty,
                () => act(new DrydockAdminDeleteBerthMessage { BerthId = id }),
                DividerAbove: ship != null));

            row.MenuButton.SetItems(items);

            var outlined = ship != null
                ? berth.BerthId == ship.BerthId || ship.BerthId == null && berth.BerthId == ship.LastBerthId
                : berth.BerthId == highlight;
            if (outlined)
                row.SetSelected(true);

            if (ship?.CharacterIndex is { } character && !empty
                && berth.OccupantShipGuid != ship.ShipGuid
                && berth.OccupantCharacter is { } other && other != character)
            {
                row.Modulate = Color.White.WithAlpha(0.45f);
                row.MenuButton.Disabled = true;
                row.ToolTip = Loc.GetString("drydock-admin-berth-other-character");
            }

            container.AddChild(row);
        }
    }

    public static List<DrydockMenuButton.Item> GrantItems(Guid owner, Action<EuiMessageBase> act)
    {
        return Enum.GetValues<ShipSizeClass>()
            .Select(cls => new DrydockMenuButton.Item(DrydockText.Class(cls.ToString()), null, true,
                () => act(new DrydockAdminGrantBerthMessage { OwnerUserId = owner, MaxSizeClass = cls.ToString() })))
            .ToList();
    }

    private static FormattedMessage Occupant(DrydockAdminBerthDto berth, DrydockAdminShipDto? selected)
    {
        var msg = new FormattedMessage();

        if (berth.OccupantName != null)
        {
            msg.AddText("| ");
            if (berth.OccupantShipGuid is { } occupant && occupant != selected?.ShipGuid)
                msg.AddLink(DrydockText.CardTitle(berth.OccupantName), ShipLink(occupant));
            else
                msg.AddText(DrydockText.CardTitle(berth.OccupantName));
            return msg;
        }

        var isLastBerth = selected != null && selected.BerthId == null && selected.LastBerthId == berth.BerthId;
        msg.PushColor(Dim);
        msg.AddText(isLastBerth
            ? Loc.GetString("drydock-admin-berth-last", ("ship", DrydockNameRules.SplitShuttleName(selected!.Name).Name))
            : Loc.GetString("shipyard-console-berth-row-empty"));
        msg.Pop();
        return msg;
    }

    public static string? BerthReason(bool empty, bool fits)
    {
        if (!empty)
            return Loc.GetString("drydock-admin-berth-occupied");

        return fits ? null : Loc.GetString("drydock-admin-berth-too-small");
    }
}
