#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._Triad.Drydock.Admin;
using Content.Client._Triad.Shipyard.UI;
using Content.Shared._Triad.Drydock.Admin;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Triad.Drydock
{
    /// <summary>
    /// The drydock admin windows as they actually draw: the timeline, a ship and a player. These
    /// build the real windows on a real client and read the control tree back. Controls are found
    /// by their XAML name, so the production surface is unchanged by being tested.
    /// </summary>
    [TestFixture]
    public sealed class DrydockAdminWindowTest
    {
        private static readonly string[] VerbKeys =
        {
            "release", "restore-to", "restore-from-sale", "cancel-offer",
        };

        /// <summary>
        /// Every verb is always in the row, in one order; the state decides which are live. A greyed
        /// verb draws its own box and its tooltip is the reason.
        /// </summary>
        [Test]
        [TestCase("Stored", new string[0])]
        [TestCase("CheckedOut", new[] { "restore-to" })]
        [TestCase("Impounded", new[] { "release", "restore-to" })]
        [TestCase("InEscrow", new[] { "cancel-offer" })]
        [TestCase("Sold", new[] { "restore-from-sale" })]
        [TestCase("Destroyed", new[] { "restore-to" })]
        [TestCase("Abandoned", new[] { "restore-to" })]
        public async Task EveryVerbIsInTheRowAndTheStateDecidesWhichAreLive(string state, string[] live)
        {
            await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });

            await pair.Client.WaitPost(() =>
            {
                var berth = state is "Stored" or "InEscrow" ? 12 : (int?) null;
                var ship = Ship("Kestrel EXP-123", state, berth);
                var window = new DrydockShipWindow(new DrydockAdminEui(), ship.ShipGuid);
                window.UpdateView(ShipView(ship, escrow: state == "InEscrow", sold: state == "Sold"));

                var verbs = Named(window, "VerbRow").Children.OfType<Button>().ToList();
                Assert.That(verbs, Has.Count.EqualTo(VerbKeys.Length + 1), "The four verbs and More.");

                Assert.Multiple(() =>
                {
                    for (var i = 0; i < VerbKeys.Length; i++)
                    {
                        var key = VerbKeys[i];
                        var button = verbs[i];
                        Assert.That(button.Text, Does.StartWith(Text($"drydock-admin-{key}")), $"{key} sits in its fixed place.");

                        var shouldBeLive = live.Contains(key);
                        Assert.That(button.Disabled, Is.EqualTo(!shouldBeLive), $"{state}: {key} is {(shouldBeLive ? "live" : "greyed")}.");
                        Assert.That(button.StyleBoxOverride != null, Is.EqualTo(!shouldBeLive), $"{state}: a greyed {key} draws the greyed box.");
                        if (!shouldBeLive)
                            Assert.That(button.ToolTip, Does.Not.StartWith("drydock-admin-"), $"{state}: a greyed {key} says why.");
                    }

                    Assert.That(verbs[^1].Disabled, Is.False, "More always has something in it.");
                });
            });

            await pair.CleanReturnAsync();
        }

        /// <summary>The ship window names its owner and character as links, and says where the ship is.</summary>
        [Test]
        public async Task TheShipWindowLinksItsOwnerAndSaysWhereItIs()
        {
            await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });

            await pair.Client.WaitPost(() =>
            {
                var ship = Ship("Kestrel EXP-123", "Stored", 12) with { CharacterIndex = 1 };
                var window = new DrydockShipWindow(new DrydockAdminEui(), ship.ShipGuid);
                window.UpdateView(ShipView(ship, false, false));

                var links = Descendants(Named(window, "DetailLines")).OfType<Label>().Select(l => l.Text).ToList();
                Assert.That(links, Does.Contain("Mara Voss"), "The owner is a link.");
                Assert.That(links, Does.Contain("Mara Ashby"), "The character is a link.");
                Assert.That(links.Any(l => l != null && l.Contains("#12")), "Where it is now links to the berths tab.");

                Assert.That(Named(window, "BerthContainer").ChildCount, Is.EqualTo(2), "One row per berth of the owner.");
                Assert.That(Named(window, "NotesContainer").ChildCount, Is.EqualTo(1), "One row per note.");
            });

            await pair.CleanReturnAsync();
        }

        /// <summary>The timeline draws one row per entry, and a ship name in a row is a link.</summary>
        [Test]
        public async Task TheTimelineDrawsOneRowPerEntryWithLinks()
        {
            await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });

            await pair.Client.WaitPost(() =>
            {
                var ship = Ship("Kestrel EXP-123", "Stored");
                var window = new DrydockAdminWindow(new DrydockAdminEui());
                var entries = Timeline(ship);
                window.UpdateState(new DrydockAdminEuiState { Entries = entries, Total = entries.Count, PageSize = 50, CurrentRoundId = 4112 });

                var container = Named(window, "TimelineContainer");
                Assert.That(container.ChildCount, Is.EqualTo(entries.Count));
                Assert.That(Descendants(container).OfType<Label>().Any(l => l.Text == ship.Name), "The ship name is a link.");
                Assert.That(Descendants(container).OfType<Label>().Any(l => l.Text == "Mara Ashby"), "The ship's character is a link beside the ship.");

                var shipWindow = new DrydockShipWindow(new DrydockAdminEui(), ship.ShipGuid);
                shipWindow.UpdateView(ShipView(ship, false, false));
                Assert.That(Named(shipWindow, "TimelineContainer").ChildCount, Is.EqualTo(ShipView(ship, false, false).Timeline.Count));
                Assert.That(((Button) Named(window, "PrevPageButton")).Disabled && ((Button) Named(window, "NextPageButton")).Disabled,
                    Is.True, "One page goes nowhere.");
            });

            await pair.CleanReturnAsync();
        }

        /// <summary>Every audit action is under exactly one checkbox, or turning a box off would hide it for good.</summary>
        [Test]
        public void EveryActionIsInExactlyOneFilter()
        {
            var grouped = DrydockAdminWindow.ActionGroups.SelectMany(g => g.Actions).ToList();
            var all = Enum.GetNames<Content.Server.Database.DrydockAuditAction>();

            Assert.Multiple(() =>
            {
                Assert.That(all.Except(grouped), Is.Empty, "An action no checkbox shows.");
                Assert.That(grouped.GroupBy(a => a).Where(g => g.Count() > 1).Select(g => g.Key), Is.Empty, "An action under two checkboxes.");
                Assert.That(grouped.Except(all), Is.Empty, "A checkbox names an action that does not exist.");
            });
        }

        /// <summary>The player window lists each character with its ships, and every berth.</summary>
        [Test]
        public async Task ThePlayerWindowGroupsShipsUnderTheirCharacter()
        {
            await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });

            await pair.Client.WaitPost(() =>
            {
                var owner = Guid.NewGuid();
                var mine = Ship("Kestrel EXP-123", "Stored", 12) with { OwnerUserId = owner, CharacterIndex = 1 };
                var shared = Ship("Harrier MIL-317", "CheckedOut", null) with { OwnerUserId = owner };
                var window = new DrydockPlayerWindow(new DrydockAdminEui(), owner);
                window.UpdateView(new DrydockAdminPlayerViewDto(
                    owner, "Mara Voss", true,
                    new List<DrydockAdminCharacterDto> { new(1, "Mara Ashby", 1, false), new(null, null, 1, false) },
                    new List<DrydockAdminShipDto> { mine, shared },
                    Berths(mine),
                    Timeline(mine),
                    15));

                var list = Named(window, "CharacterContainer");
                Assert.That(list.Children.OfType<ContainerButton>().Count(), Is.EqualTo(2), "One row per ship.");
                Assert.That(list.Children.OfType<RichTextLabel>().Count(), Is.EqualTo(2), "One heading per character, Shared included.");
                Assert.That(Named(window, "BerthContainer").Children.OfType<DrydockBerthRow>().Count(), Is.EqualTo(2));
            });

            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task NothingRunsPastTheShipWindowEdgeAtItsMinimumSize()
        {
            await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });

            await pair.Client.WaitPost(() =>
            {
                var ship = Ship("Kestrel EXP-123", "CheckedOut", berth: null);
                var window = new DrydockShipWindow(new DrydockAdminEui(), ship.ShipGuid);
                window.UpdateView(ShipView(ship, false, false));

                var min = window.MinSize;
                LayOut(window, min);

                var watched = new List<Control>
                {
                    Named(window, "ReasonInput"),
                    Named(window, "NoteInput"),
                    Named(window, "AddNoteButton"),
                    Named(window, "TimelineSearch"),
                };
                watched.AddRange(Named(window, "VerbRow").Children);

                Assert.Multiple(() =>
                {
                    foreach (var control in watched)
                    {
                        var right = RightEdge(control, window);
                        Assert.That(right, Is.LessThanOrEqualTo(min.X + 0.5f),
                            $"{control.Name ?? control.GetType().Name} ends at {right}, past the {min.X} wide window.");
                    }
                });
            });

            await pair.CleanReturnAsync();
        }

        /// <summary>Nothing the windows draw may come out as a raw Fluent key.</summary>
        [Test]
        public async Task NothingIsDrawnAsARawLocaleKey()
        {
            await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });

            await pair.Client.WaitPost(() =>
            {
                var eui = new DrydockAdminEui();
                var ship = Ship("Kestrel EXP-123", "InEscrow", berth: 12);

                var main = new DrydockAdminWindow(eui);
                main.UpdateState(new DrydockAdminEuiState { Entries = Timeline(ship), Total = 3, PageSize = 50 });

                var shipWindow = new DrydockShipWindow(eui, ship.ShipGuid);
                shipWindow.UpdateView(ShipView(ship, escrow: true, sold: false));

                var playerWindow = new DrydockPlayerWindow(eui, ship.OwnerUserId);
                playerWindow.UpdateView(new DrydockAdminPlayerViewDto(ship.OwnerUserId, "Mara Voss", false,
                    new List<DrydockAdminCharacterDto> { new(3, null, 1, true) },
                    new List<DrydockAdminShipDto> { ship with { CharacterIndex = 3 } },
                    Berths(ship), Timeline(ship), null));

                var raw = new Control[] { main, shipWindow, playerWindow }
                    .SelectMany(w => Descendants(w).OfType<Label>().Select(l => l.Text)
                        .Concat(Descendants(w).OfType<Button>().Select(b => b.Text))
                        .Concat(Descendants(w).OfType<RichTextLabel>().Select(r => r.GetMessage()))
                        .Concat(Descendants(w).Select(c => c.ToolTip)))
                    .Where(t => !string.IsNullOrEmpty(t) && (t.Contains("drydock-admin-") || t.Contains("shipyard-console-")))
                    .ToList();

                Assert.That(raw, Is.Empty, "A key drawn as text is a key with no entry in the ftl.");

                var unlabelled = Enum.GetNames<Content.Server.Database.DrydockAuditAction>()
                    .Select(a => $"drydock-admin-action-{a}")
                    .Concat(Enum.GetNames<Content.Server.Database.DrydockShipState>().Select(s => $"drydock-admin-chip-{s}"))
                    .Concat(DrydockAdminWindow.ActionGroups.Select(g => $"drydock-admin-filter-{g.Key}"))
                    .Where(key => Text(key) == key)
                    .ToList();
                Assert.That(unlabelled, Is.Empty, "An action, state or filter with no label renders as its own key.");

                Assert.That(Text("drydock-admin-not-a-real-key"), Is.EqualTo("drydock-admin-not-a-real-key"));
            });

            await pair.CleanReturnAsync();
        }

        // ------------------------------------------------------------------ helpers

        private static string Text(string key) => Loc.GetString(key);

        private static IEnumerable<Control> Descendants(Control root)
        {
            foreach (var child in root.Children)
            {
                yield return child;
                foreach (var deeper in Descendants(child))
                    yield return deeper;
            }
        }

        private static Control Named(Control root, string name)
            => Descendants(root).Single(c => c.Name == name);

        private static void LayOut(Control window, Vector2 size)
        {
            window.SetSize = size;
            window.Measure(size);
            window.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
        }

        private static float RightEdge(Control control, Control window)
        {
            var x = control.Position.X + control.Width;
            for (var parent = control.Parent; parent != null && parent != window; parent = parent.Parent)
                x += parent.Position.X;
            return x;
        }

        private static DrydockAdminShipDto Ship(string name, string state, int? berth = 12, int? lastBerth = 12) => new(
            Guid.NewGuid(), name, Guid.NewGuid(), "Mara Voss", state,
            "Cutter", "TestVessel", BerthId: berth, LastBerthId: lastBerth, CheckedOutRoundId: 4112,
            DateTime.UtcNow, CurrentRevision: 7, LiveThisRound: false,
            EscrowExpiresAt: state == "InEscrow" ? DateTime.UtcNow.AddMinutes(27) : null);

        private static List<DrydockAdminAuditDto> Timeline(DrydockAdminShipDto ship) => new()
        {
            new(1, DateTime.UtcNow, "Store", ship.OwnerUserId, "Mara Voss", null, null, 7, 12, 4112, null, ship.Name, ship.ShipGuid, ship.OwnerUserId, "Mara Voss", true, 1, "Mara Ashby"),
            new(2, DateTime.UtcNow.AddMinutes(-5), "AccessRefused", Guid.NewGuid(), "Dov Ashkenazi", ship.OwnerUserId, "Mara Voss", null, null, 4112, null, ship.Name, ship.ShipGuid, ship.OwnerUserId, "Mara Voss"),
            new(3, DateTime.UtcNow.AddMinutes(-9), "Note", Guid.NewGuid(), "Rook", ship.OwnerUserId, "Mara Voss", 7, 12, 4112, "ticket #91", ship.Name, ship.ShipGuid, ship.OwnerUserId, "Mara Voss"),
        };

        /// <summary>Berth 12 holds the ship when it is berthed there; berth 15 is always empty.</summary>
        private static List<DrydockAdminBerthDto> Berths(DrydockAdminShipDto ship)
        {
            var inTwelve = ship.BerthId == 12;
            return new List<DrydockAdminBerthDto>
            {
                new(12, "Cutter", "Purchased", 2500,
                    inTwelve ? ship.ShipGuid : Guid.NewGuid(),
                    inTwelve ? ship.Name : "Harrier MIL-317",
                    "Cutter",
                    inTwelve ? ship.State : "Stored"),
                new(15, "Frigate", "Purchased", 10000, null, null, null, null),
            };
        }

        private static DrydockAdminShipViewDto ShipView(DrydockAdminShipDto ship, bool escrow, bool sold) => new(
            ship,
            ship.CharacterIndex != null ? "Mara Ashby" : null,
            new List<DrydockAdminCharacterDto> { new(1, "Mara Ashby", 1, false), new(2, "Tomas Reyes", 0, false) },
            new List<DrydockAdminRevisionDto>
            {
                new(7, "PlayerStore", DateTime.UtcNow, 4112, null, null, 2048, true, null, 24000),
                new(6, "PlayerStore", DateTime.UtcNow.AddDays(-1), 4100, null, null, 2000, true, null, 23000),
            },
            Timeline(ship),
            new List<DrydockAdminNoteDto> { new(DateTime.UtcNow, Guid.NewGuid(), "Rook", 4112, "ticket #91") },
            escrow
                ? new DrydockAdminEscrowDto(1, ship.OwnerUserId, "Mara Voss", Guid.NewGuid(), "Tomas Reyes",
                    DateTime.UtcNow, DateTime.UtcNow.AddMinutes(27), 40)
                : null,
            sold ? new DrydockAdminSaleDto(8400, DateTime.UtcNow, 12300) : null,
            Berths(ship),
            50);
    }
}
