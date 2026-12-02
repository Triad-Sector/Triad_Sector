using Content.Shared.Whitelist;
using Content.Shared._NF.Shipyard.BUI;
using Robust.Shared.Prototypes;
using Robust.Shared.Audio;
using Content.Shared.Paper;

namespace Content.Shared._NF.Shipyard.Components;

public sealed partial class ShipyardConsoleComponent : Component
{
    /// <summary>
    /// Who may use this console's drydock. Named for the ship saving it once gated.
    /// </summary>
    [DataField]
    public EntityWhitelist? ShipSaveWhitelist;

    /// <summary>
    /// Triad - Who is barred from this console's drydock. Named for the ship saving it once gated.
    /// </summary>
    [DataField]
    public EntityWhitelist? ShipSaveBlacklist;

    [DataField]
    public EntProtoId<PaperComponent> TaxReportPaper = "PaperTfaTaxReport";

    [DataField]
    public LocId TaxReportLoc = "tfa-paper-ship-tax-text";

    [DataField]
    public SoundSpecifier TaxReportPrintSound = new SoundPathSpecifier("/Audio/Machines/printer.ogg");

    [DataField]
    public int TaxReportTypeColumnWidth = 32;

    [DataField]
    public int TaxReportAmountColumnWidth = 17;

    /// <summary>
    /// The drydock tab's state for whoever is currently at this console: the lists a
    /// refresh reads from the database, the access and reissue flags read from the world at the
    /// same swap, and the live store/retrieve percentage. See <see cref="DrydockTabState"/>.
    public DrydockTabState CachedDrydock = DrydockTabState.Empty;

    /// <summary>
    /// Legacy saves this operator may import, cached for the same reason
    /// <see cref="CachedDrydock"/> is. Kept as its own field rather than folded into
    /// <see cref="CachedDrydock"/>: it is written from the import message handlers, not the
    /// drydock refresh, and answers a manifest the client sends rather than a database read.
    /// </summary>
    public List<DrydockImportShipInfo> CachedImportables = new();

    /// <summary>
    /// The candidates behind <see cref="CachedImportables"/>, keyed by the client's file id.
    ///
    /// <para>This is what makes an import message safe to act on: it may only name a file the server
    /// itself just offered, and the hash recorded here is compared with the one re-derived from the
    /// payload, so a modified client cannot send one file's id with another file's bytes. Cleared
    /// and rebuilt on every manifest.</para>
    /// </summary>
    public Dictionary<string, Events.DrydockImportCandidate> OfferedImports = new();

    /// <summary>
    /// The account the offered imports were judged for. A console is not single-occupancy, and
    /// a list built for one captain must not be spendable by the next one to walk up to it.
    /// </summary>
    public Guid? ImportOfferAccount;

    /// <summary>
    /// If an import is currently in progress on this console.
    ///
    /// <para>An import awaits the database several times before it files anything, and the ledger
    /// that would catch a duplicate is only consulted under enforce, so on a notifying server nothing
    /// else stands between a double press and one save becoming two ships in two berths.</para>
    /// </summary>
    public bool ImportInProgress;
}
