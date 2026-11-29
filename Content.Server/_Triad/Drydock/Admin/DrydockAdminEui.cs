using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._NF.Bank;
using Content.Server._NF.Shipyard.Systems;
using Content.Server._Triad.Market;
using Content.Server.Database;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Server.Preferences.Managers;
using Content.Shared._NF.Bank;
using Content.Shared._NF.Bank.Components;
using Content.Shared._Triad.CCVar;
using Content.Shared._Triad.Drydock.Admin;
using Content.Shared._Triad.ShipSize;
using Content.Shared.Eui;
using Content.Shared.Preferences;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Network;

namespace Content.Server._Triad.Drydock.Admin;

/// <summary>
/// The drydock admin panel. The EUI state is one page of the timeline across every player; ship and
/// player windows are opened from its links, and each gets its own view message. After every action
/// the timeline and every open window are read again, so no window shows a decision that did not
/// happen. Whether a ship is lost is the admin's call; the one guard is that a hull still in the
/// world cannot be restored.
/// </summary>
public sealed partial class DrydockAdminEui : BaseEui
{
    [Dependency] private DrydockStore _store = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IEntityManager _entMan = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IServerPreferencesManager _prefs = default!;
    [Dependency] private IServerDbManager _db = default!;
    [Dependency] private ILogManager _logManager = default!;

    private readonly ISawmill _sawmill;

    private const int PageSize = 50;
    private const int ViewTimelineLimit = 300;

    private int _page;
    private string? _search;
    private HashSet<DrydockAuditAction>? _actions;
    private int? _round;
    private bool _ascending;

    private readonly HashSet<Guid> _openShips = new();
    private readonly Dictionary<Guid, int?> _openPlayers = new();

    private DrydockAdminEuiState _state = new();
    private int _timelineGeneration;

    public DrydockAdminEui()
    {
        IoCManager.InjectDependencies(this);
        _sawmill = _logManager.GetSawmill("drydock.admin");
    }

    public override void Opened()
    {
        base.Opened();
        _ = Guarded(RefreshTimelineAsync);
    }

    private async Task Guarded(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception e)
        {
            _sawmill.Error($"Drydock admin panel read failed: {e}");
            Send(new DrydockAdminNoticeMessage { Notice = $"Failed: {e.Message}" });
        }
    }

    public override EuiStateBase GetNewState()
    {
        return _state;
    }

    private int CurrentRoundId()
    {
        return _entMan.System<GameTicker>().RoundId;
    }

    private int? RoundForAudit()
    {
        return _entMan.System<GameTicker>().RoundIdOrNull;
    }

    private Guid AdminId => Player.UserId.UserId;

    // Taken from AdminLogsEui: messages to the client beside the state

    private void Send(EuiMessageBase message)
    {
        if (!IsShutDown)
            SendMessage(message);
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        switch (msg)
        {
            case DrydockAdminTimelineRequestMessage req:
                _page = Math.Max(0, req.Page);
                _search = Clean(req.Search);
                _round = req.Round;
                _ascending = req.Ascending;
                _actions = req.Actions?
                    .Select(a => Enum.TryParse<DrydockAuditAction>(a, out var action) ? action : (DrydockAuditAction?) null)
                    .OfType<DrydockAuditAction>()
                    .ToHashSet();
                _ = Guarded(RefreshTimelineAsync);
                break;

            case DrydockAdminOpenShipMessage open:
                _openShips.Add(open.ShipGuid);
                _ = Guarded(() => SendShipViewAsync(open.ShipGuid));
                break;

            case DrydockAdminOpenPlayerMessage open:
                _openPlayers[open.UserId] = open.Berth;
                _ = Guarded(() => SendPlayerViewAsync(open.UserId));
                break;

            case DrydockAdminCloseViewMessage close:
                if (close.ShipGuid is { } closedShip)
                    _openShips.Remove(closedShip);
                if (close.UserId is { } closedPlayer)
                    _openPlayers.Remove(closedPlayer);
                break;

            case DrydockAdminSetCharacterMessage setChar:
                _ = Act(async () =>
                {
                    var result = await _store.TryAdminSetShipCharacter(setChar.ShipGuid, setChar.Slot, AdminId, RoundForAudit(), Clean(setChar.Reason));
                    if (result != DrydockBerthResult.Success)
                        return $"Refused: {result}.";

                    await KickConsolesOf(setChar.ShipGuid);
                    return "Moved to the other character.";
                });
                break;

            case DrydockAdminAddNoteMessage note:
                _ = Act(async () =>
                {
                    if (Clean(note.Text) is not { } text)
                        return "Refused: the note is empty.";

                    return await _store.AddNote(note.ShipGuid, AdminId, RoundForAudit(), text)
                        ? "Note added."
                        : "Refused: unknown ship.";
                });
                break;

            case DrydockAdminImpoundMessage impound:
                _ = Act(async () =>
                {
                    var terms = new DrydockImpound(impound.FeePercent, Clean(impound.Reason), impound.Redeemable, AdminId);
                    var drydock = _entMan.System<DrydockSystem>();

                    // A hull still in the world has to be taken out of it first, or the grid flies
                    // on with a row that says it is impounded.
                    if (drydock.TryGetLiveShipGrid(impound.ShipGuid, out var grid))
                    {
                        var header = await _store.GetShipHeader(impound.ShipGuid);
                        if (header == null)
                            return "Refused: unknown ship.";

                        var (result, _) = await drydock.TryImpoundShip(grid, header.OwnerUserId, RoundForAudit(), terms);
                        if (result != DrydockStoreResult.Success)
                            return ImpoundRefusalText(result);

                        KickConsoles(header.OwnerUserId);
                        return "Impounded; the hull is in the lot.";
                    }

                    var (outcome, fee) = await _store.TryImpoundStored(impound.ShipGuid, terms, RoundForAudit());
                    if (outcome != DrydockBerthResult.Success)
                    {
                        return outcome switch
                        {
                            DrydockBerthResult.NotFound => "Refused: unknown ship.",
                            DrydockBerthResult.WrongState => "Refused: only a ship in a berth can be impounded from here. Withdraw a standing offer first; a sold, written-off or abandoned row is a verdict, not a hull.",
                            _ => $"Refused: {outcome}.",
                        };
                    }

                    await KickConsolesOf(impound.ShipGuid);
                    return $"Impounded. Fee {BankSystemExtensions.ToSpesoString(fee)}.";
                });
                break;

            case DrydockAdminReleaseImpoundMessage release:
                _ = Act(async () =>
                {
                    var reason = Clean(release.Reason) ?? "released by admin";
                    var (outcome, berth) = await _store.TryReleaseImpound(release.ShipGuid, null, AdminId, RoundForAudit(), reason);
                    if (outcome == DrydockBerthResult.Success)
                    {
                        await KickConsolesOf(release.ShipGuid);
                        return $"Released into berth #{berth}.";
                    }

                    return outcome switch
                    {
                        DrydockBerthResult.WrongState => "Refused: that ship is not impounded.",
                        DrydockBerthResult.NoBerth => "Refused: the owner has no free berth. Grant one, or vacate one and use Restore to….",
                        DrydockBerthResult.BerthTooSmall => "Refused: no free berth of the owner's fits this hull. Grant a larger one.",
                        DrydockBerthResult.BerthOccupied => "Refused: the berth was taken in the same instant. Try again.",
                        DrydockBerthResult.NotFound => "Refused: unknown ship.",
                        _ => $"Refused: {outcome}.",
                    };
                });
                break;

            case DrydockAdminCancelOfferMessage cancel:
                _ = Act(async () =>
                {
                    var resolved = await _store.TryResolveTransfer(cancel.TransferId, DrydockTransferResolution.Cancelled, AdminId, RoundForAudit(),
                        adminOverride: true, reason: Clean(cancel.Reason) ?? "cancelled by admin");
                    if (resolved != null)
                    {
                        KickConsoles(resolved.FromUserId);
                        KickConsoles(resolved.ToUserId);
                    }
                    return resolved != null ? "Offer withdrawn; the ship is stored again." : "No standing offer by that id.";
                });
                break;

            case DrydockAdminRestoreMessage restore:
                _ = Act(async () =>
                {
                    var reason = Clean(restore.Reason) ?? "restored by admin";
                    var outcome = await _entMan.System<DrydockSystem>().TryAdminRestore(restore.ShipGuid, restore.BerthId, AdminId, RoundForAudit(), reason);
                    if (outcome == DrydockBerthResult.Success)
                        await KickConsolesOf(restore.ShipGuid);
                    return RestoreOutcomeText(outcome);
                });
                break;

            case DrydockAdminRestoreFromSaleMessage undo:
                _ = Act(() => RestoreFromSale(undo));
                break;

            case DrydockAdminMoveMessage move:
                _ = Act(async () =>
                {
                    var outcome = await _store.TryMoveShip(move.ShipGuid, move.BerthId, AdminId, RoundForAudit(), Clean(move.Reason));
                    if (outcome == DrydockBerthResult.Success)
                        await KickConsolesOf(move.ShipGuid);
                    return outcome switch
                    {
                        DrydockBerthResult.Success => move.BerthId is null ? "Berth vacated." : "Ship moved.",
                        DrydockBerthResult.WrongState when move.BerthId is null => "Refused: a stored ship lives in its berth and an escrow ship keeps it for the offer. Vacating is for a hull that is out and still shown in its slot.",
                        DrydockBerthResult.WrongState => "Refused: only a stored ship can be moved into a berth.",
                        DrydockBerthResult.BerthTooSmall => "Refused: that berth cannot hold this hull.",
                        DrydockBerthResult.BerthOccupied => "Refused: that berth is occupied.",
                        _ => $"Refused: {outcome}.",
                    };
                });
                break;

            case DrydockAdminGrantBerthMessage grant:
                _ = Act(async () =>
                {
                    if (!ShipSizeRules.TryParseClass(grant.MaxSizeClass, out var sizeClass))
                        return "Refused: not a size class.";

                    var id = await _store.AddBerth(grant.OwnerUserId, sizeClass, DrydockBerthKind.Granted, 0, AdminId, RoundForAudit());
                    KickConsoles(grant.OwnerUserId);
                    return $"Granted {sizeClass} berth #{id}.";
                });
                break;

            case DrydockAdminDeleteBerthMessage delBerth:
                _ = Act(async () =>
                {
                    var (outcome, removed) = await _store.TryRemoveBerth(delBerth.BerthId, null, DrydockAuditAction.BerthDelete, AdminId, RoundForAudit());
                    if (outcome == DrydockBerthResult.Success && removed != null)
                        KickConsoles(removed.OwnerUserId);
                    return outcome switch
                    {
                        DrydockBerthResult.Success => $"Berth #{delBerth.BerthId} deleted.",
                        DrydockBerthResult.BerthOccupied => "Refused: the berth holds a ship. Move it first.",
                        _ => $"Refused: {outcome}.",
                    };
                });
                break;

            case DrydockAdminPromoteRevisionMessage promote:
                _ = Act(async () =>
                {
                    var keep = _cfg.GetCVar(TriadCCVars.DrydockKeepBlobs);
                    var (outcome, revision) = await _store.TryPromoteRevision(promote.ShipGuid, promote.Revision, AdminId, RoundForAudit(), Clean(promote.Reason), keep);
                    return outcome == DrydockBerthResult.Success
                        ? $"Revision {promote.Revision} promoted as revision {revision}."
                        : "Refused: that revision has no document left to promote.";
                });
                break;

            case DrydockAdminDeleteShipMessage delShip:
                _ = Act(async () =>
                {
                    if (_entMan.System<DrydockSystem>().IsShipLive(delShip.ShipGuid))
                        return "Refused: a live grid still carries this hull this round.";

                    var header = await _store.GetShipHeader(delShip.ShipGuid);
                    var outcome = await _store.TryDeleteShip(delShip.ShipGuid, AdminId, RoundForAudit(), Clean(delShip.Reason));
                    if (outcome == DrydockBerthResult.Success && header != null)
                        KickConsoles(header.OwnerUserId);

                    return outcome == DrydockBerthResult.Success
                        ? "Ship record deleted. Its timeline is kept."
                        : $"Refused: {outcome}.";
                });
                break;
        }
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>
    /// What the notice says when the pipeline would not take a live hull. The last two hand the
    /// hull back emptied: the occupants an impound moves off are not put back.
    /// </summary>
    private static string ImpoundRefusalText(DrydockStoreResult result)
    {
        return result switch
        {
            DrydockStoreResult.Disabled => "Refused: the drydock is off or read-only (triad.drydock.enabled, triad.drydock.read_only).",
            DrydockStoreResult.InProgress => "Refused: that hull is already inside a drydock pipeline. Try again when it finishes.",
            DrydockStoreResult.SerializeFailed => "Refused: the hull would not serialize. Nothing was filed; the hull was handed back, without anyone who was aboard.",
            DrydockStoreResult.ValidationFailed => "Refused: the document would not read back. Nothing was filed; the hull was handed back, without anyone who was aboard.",
            DrydockStoreResult.Cancelled => "Refused: the store was cancelled before it finished. Nothing was filed; the hull was handed back, without anyone who was aboard.",
            _ => $"Refused: {result}.",
        };
    }

    private static string RestoreOutcomeText(DrydockBerthResult outcome)
    {
        return outcome switch
        {
            DrydockBerthResult.Success => "Ship restored to the drydock.",
            DrydockBerthResult.WrongState => "Refused: the ship is already stored, or a live grid still carries it this round.",
            DrydockBerthResult.BerthTooSmall => "Refused: that berth cannot hold this hull. Grant a larger one.",
            DrydockBerthResult.BerthOccupied => "Refused: that berth is occupied.",
            DrydockBerthResult.NotFound => "Refused: unknown ship, or the berth is not the owner's.",
            _ => $"Refused: {outcome}.",
        };
    }

    /// <summary>
    /// Undoes a sale. Money first, because a refusal there must leave the ship sold; then the
    /// restore, which the live-grid guard can still refuse, in which case the money goes back.
    /// </summary>
    private async Task<string> RestoreFromSale(DrydockAdminRestoreFromSaleMessage undo)
    {
        var header = await _store.GetShipHeader(undo.ShipGuid);
        if (header is not { State: DrydockShipState.Sold })
            return "Refused: that ship is not sold.";

        var sale = await _store.GetLastSale(undo.ShipGuid);
        var given = Clean(undo.Reason);
        var took = 0;
        if (undo.TakeMoneyBack)
        {
            if (sale == null)
                return "Refused: no sale price is on file for this ship. Untick taking the money back and give a reason.";

            if (!await TryTakeBack(header.OwnerUserId, header.CharacterIndex, sale.Value.Price))
                return $"Refused: the owner's balance cannot cover {sale.Value.Price}. Untick taking the money back and give a reason.";

            took = sale.Value.Price;
        }
        else if (given == null)
        {
            return "Refused: leaving the money with the owner needs a reason.";
        }

        var reason = given ?? "sale reversed by admin";
        var outcome = await _entMan.System<DrydockSystem>().TryAdminRestore(undo.ShipGuid, undo.BerthId, AdminId, RoundForAudit(), reason, fromSale: true);
        if (outcome != DrydockBerthResult.Success)
        {
            if (took > 0 && !await TryGiveBack(header.OwnerUserId, header.CharacterIndex, took))
                return $"{RestoreOutcomeText(outcome)} {took} was taken from the owner and could NOT be returned automatically; fix their balance by hand.";

            return RestoreOutcomeText(outcome);
        }

        KickConsoles(header.OwnerUserId);

        try
        {
            await _store.WriteAudit(new DrydockAudit
            {
                ShipGuid = undo.ShipGuid,
                ShipName = header.ShipName,
                BerthId = undo.BerthId,
                Action = DrydockAuditAction.SaleReversed,
                ActorUserId = AdminId,
                SubjectUserId = header.OwnerUserId,
                Revision = header.CurrentRevision,
                RoundId = RoundForAudit(),
                Reason = took > 0 ? $"took back {took}: {reason}" : $"money left with the owner: {reason}",
                CreatedAt = DateTime.UtcNow,
            });
        }
        catch (Exception e)
        {
            _sawmill.Error($"Drydock admin: sale reversal of {undo.ShipGuid} done, but its audit row failed: {e}");
        }

        return took > 0 ? $"Sale reversed; {took} taken back from the owner." : "Sale reversed; the owner keeps the money.";
    }

    // ---------------------------------------------------------------- Money

    /// <summary>
    /// The bank the ship's character uses: the live body while that character is the one played,
    /// else its saved profile. A shared ship (no slot) uses the selected character.
    /// </summary>
    private async Task<(EntityUid? Live, PlayerPreferences? Prefs, HumanoidCharacterProfile? Profile)> ShipBank(Guid owner, int? slot)
    {
        var prefs = await LoadPrefs(owner);
        var index = slot ?? prefs?.SelectedCharacterIndex;

        if ((prefs == null || index == prefs.SelectedCharacterIndex)
            && TryOwnerEntity(owner, out var ent)
            && _entMan.HasComponent<BankAccountComponent>(ent))
        {
            return (ent, prefs, null);
        }

        if (prefs == null || index is not { } i || !prefs.Characters.TryGetValue(i, out var character) || character is not HumanoidCharacterProfile profile)
            return (null, prefs, null);

        return (null, prefs, profile);
    }

    /// <summary>The balance of the ship's character as the bank sees it. Null when it cannot be read.</summary>
    private async Task<int?> OwnerBalance(Guid owner, int? slot)
    {
        var (live, _, profile) = await ShipBank(owner, slot);
        if (live is { } ent && _entMan.TryGetComponent<BankAccountComponent>(ent, out var bank))
            return bank.Balance;

        return profile?.BankBalance;
    }

    private async Task<bool> TryTakeBack(Guid owner, int? slot, int amount)
    {
        var bank = _entMan.System<BankSystem>();
        var (live, prefs, profile) = await ShipBank(owner, slot);
        if (live is { } ent)
            return bank.TryBankWithdraw(ent, amount, new MarketRecord { Kind = MarketTransactionKind.AdminAdjust });

        if (prefs == null || profile == null)
            return false;

        return await bank.TryBankWithdrawOffline(new NetUserId(owner), prefs, profile, amount);
    }

    private async Task<bool> TryGiveBack(Guid owner, int? slot, int amount)
    {
        var bank = _entMan.System<BankSystem>();
        var (live, prefs, profile) = await ShipBank(owner, slot);
        if (live is { } ent)
            return bank.TryBankDeposit(ent, amount, new MarketRecord { Kind = MarketTransactionKind.AdminAdjust });

        if (prefs == null || profile == null)
            return false;

        return await bank.TryBankDepositOffline(new NetUserId(owner), prefs, profile, amount);
    }

    private bool TryOwnerEntity(Guid owner, out EntityUid entity)
    {
        entity = default;
        if (!_players.TryGetSessionById(new NetUserId(owner), out var session) || session.AttachedEntity is not { } ent || !_entMan.EntityExists(ent))
            return false;

        entity = ent;
        return true;
    }

    /// <summary>Cached preferences when the account has been seen this boot, else the saved ones.</summary>
    private async Task<PlayerPreferences?> LoadPrefs(Guid owner)
    {
        var id = new NetUserId(owner);
        if (_prefs.TryGetCachedPreferences(id, out var cached))
            return cached;

        return await _db.GetPlayerPreferencesAsync(id, CancellationToken.None);
    }

    /// <summary>The account's open drydock tabs re-read after an admin action.</summary>
    private void KickConsoles(Guid owner)
    {
        _entMan.System<ShipyardSystem>().KickDrydockRefreshForAccount(owner);
    }

    private async Task KickConsolesOf(Guid shipGuid)
    {
        if (await _store.GetShipHeader(shipGuid) is { } header)
            KickConsoles(header.OwnerUserId);
        else
            _entMan.System<ShipyardSystem>().KickDrydockRefreshAll();
    }

    // ---------------------------------------------------------------- Views

    /// <summary>Runs one admin action, tells the window that sent it the outcome, and reads everything open again.</summary>
    private async Task Act(Func<Task<string>> action)
    {
        string notice;
        try
        {
            notice = await action();
        }
        catch (Exception e)
        {
            notice = $"Failed: {e.Message}";
        }

        Send(new DrydockAdminNoticeMessage { Notice = notice });

        var refreshes = new List<Task> { Guarded(RefreshTimelineAsync) };
        refreshes.AddRange(_openShips.ToList().Select(ship => Guarded(() => SendShipViewAsync(ship))));
        refreshes.AddRange(_openPlayers.Keys.ToList().Select(player => Guarded(() => SendPlayerViewAsync(player))));
        await Task.WhenAll(refreshes);
    }

    private async Task RefreshTimelineAsync()
    {
        // A slower read started before a newer request must not overwrite its page.
        var generation = ++_timelineGeneration;

        var (rows, total) = await _store.QueryTimeline(new DrydockTimelineFilter(_search, _actions, _round, _ascending), _page, PageSize);
        var entries = await ToAuditDtos(rows);

        if (generation != _timelineGeneration || IsShutDown)
            return;

        _state = new DrydockAdminEuiState
        {
            Entries = entries,
            Total = total,
            Page = _page,
            PageSize = PageSize,
            Ascending = _ascending,
            Round = _round,
            CurrentRoundId = CurrentRoundId(),
        };
        StateDirty();
    }

    private async Task SendShipViewAsync(Guid shipGuid)
    {
        var detail = await _store.GetShipDetail(shipGuid);
        if (detail == null)
        {
            Send(new DrydockAdminShipViewMessage { ShipGuid = shipGuid });
            return;
        }

        var ship = detail.Ship;
        var owner = ship.OwnerUserId;

        var offerTask = ship.State == DrydockShipState.InEscrow ? _store.GetPendingOfferForShip(shipGuid) : Task.FromResult<DrydockTransfer?>(null);
        var saleTask = ship.State == DrydockShipState.Sold ? _store.GetLastSale(shipGuid) : Task.FromResult<(int Price, DateTime At)?>(null);
        var balanceTask = ship.State == DrydockShipState.Sold ? OwnerBalance(owner, ship.CharacterIndex) : Task.FromResult<int?>(null);
        var berthsTask = _store.GetBerths(owner);
        var charactersTask = _store.GetOwnerCharacters(owner);
        var timelineTask = ToAuditDtos(detail.Timeline);
        await Task.WhenAll(offerTask, saleTask, balanceTask, berthsTask, charactersTask, timelineTask);

        var escrow = await offerTask;
        var sale = await saleTask;
        var characters = await charactersTask;
        var timeline = await timelineTask;

        var ids = new HashSet<Guid> { owner };
        foreach (var r in detail.Revisions)
        {
            if (r.ActorUserId is { } a)
                ids.Add(a);
        }
        if (escrow != null)
        {
            ids.Add(escrow.FromUserId);
            ids.Add(escrow.ToUserId);
        }
        var names = await ResolveNames(ids);

        DrydockAdminEscrowDto? escrowDto = null;
        if (escrow != null)
        {
            // The same preference the accept applies: smallest free berth of the recipient's that fits.
            var recipientBerths = await _store.GetBerths(escrow.ToUserId);
            int? lands = ShipSizeRules.OrderByFitPreference(
                    recipientBerths.Where(s => s.Occupant == null && ShipSizeRules.Fits(ship.SizeClass, s.Berth.MaxSizeClass)),
                    s => s.Berth.MaxSizeClass,
                    s => s.Berth.BerthId)
                .Select(s => (int?) s.Berth.BerthId)
                .FirstOrDefault();

            escrowDto = new DrydockAdminEscrowDto(
                escrow.Id,
                escrow.FromUserId,
                names.GetValueOrDefault(escrow.FromUserId),
                escrow.ToUserId,
                names.GetValueOrDefault(escrow.ToUserId),
                escrow.CreatedAt,
                escrow.ExpiresAt,
                lands);
        }

        var revisions = detail.Revisions.Select(r => new DrydockAdminRevisionDto(
            r.Revision,
            r.Kind.ToString(),
            r.CreatedAt,
            r.CreatedRoundId,
            r.ActorUserId,
            r.ActorUserId is { } a ? names.GetValueOrDefault(a) : null,
            r.SizeBytes,
            detail.RevisionsWithBlob.Contains(r.Revision),
            r.DerivedFromRevision,
            r.AppraisedValue)).ToList();

        var notes = timeline
            .Where(t => t.Action == nameof(DrydockAuditAction.Note))
            .Select(t => new DrydockAdminNoteDto(t.At, t.ActorUserId, t.ActorName, t.RoundId, t.Reason ?? string.Empty))
            .ToList();

        // Notes written before they became timeline rows.
        if (Clean(ship.AdminNotes) is { } legacy)
            notes.Add(new DrydockAdminNoteDto(ship.CreatedAt, null, null, null, legacy));

        var saleDto = sale is { } s ? new DrydockAdminSaleDto(s.Price, s.At, await balanceTask) : null;
        var live = _entMan.System<DrydockSystem>().LiveShipIds();

        var view = new DrydockAdminShipViewDto(
            ToDto(ship, names, live, escrow, sale?.Price),
            ship.CharacterIndex is { } slot ? characters.FirstOrDefault(c => c.Slot == slot)?.Name : null,
            characters.Select(ToCharacterDto).ToList(),
            revisions,
            timeline,
            notes,
            escrowDto,
            saleDto,
            ToBerthDtos(await berthsTask),
            _entMan.System<DrydockSystem>().RoundEndFeePercent);

        Send(new DrydockAdminShipViewMessage { ShipGuid = shipGuid, View = view });
    }

    private async Task SendPlayerViewAsync(Guid userId)
    {
        var highlight = _openPlayers.GetValueOrDefault(userId);

        var shipsTask = _store.GetShipsByOwner(userId);
        var berthsTask = _store.GetBerths(userId);
        var charactersTask = _store.GetOwnerCharacters(userId);
        var auditTask = _store.GetOwnerTimeline(userId, ViewTimelineLimit);
        await Task.WhenAll(shipsTask, berthsTask, charactersTask, auditTask);

        var ships = await shipsTask;
        var offersTask = _store.GetPendingOffersForShips(ships.Where(s => s.State == DrydockShipState.InEscrow).Select(s => s.ShipGuid));
        var salesTask = _store.GetLastSales(ships.Where(s => s.State == DrydockShipState.Sold).Select(s => s.ShipGuid));
        var timelineTask = ToAuditDtos(await auditTask);
        var namesTask = ResolveNames(new HashSet<Guid> { userId });
        await Task.WhenAll(offersTask, salesTask, timelineTask, namesTask);

        var offers = await offersTask;
        var sales = await salesTask;
        var names = await namesTask;
        var live = _entMan.System<DrydockSystem>().LiveShipIds();

        var online = _players.TryGetSessionById(new NetUserId(userId), out _);
        var name = names.GetValueOrDefault(userId) ?? userId.ToString();

        var view = new DrydockAdminPlayerViewDto(
            userId,
            name,
            online,
            (await charactersTask).Select(ToCharacterDto).ToList(),
            ships.Select(s => ToDto(s, names, live, offers.GetValueOrDefault(s.ShipGuid),
                sales.TryGetValue(s.ShipGuid, out var sale) ? sale.Price : null)).ToList(),
            ToBerthDtos(await berthsTask),
            await timelineTask,
            highlight);

        Send(new DrydockAdminPlayerViewMessage { View = view });
    }

    /// <summary>
    /// Timeline rows with names resolved, the owner each row links to (the ship's owner now, else
    /// the berth's, else whoever the row was about) and the ship's character now.
    /// </summary>
    private async Task<List<DrydockAdminAuditDto>> ToAuditDtos(List<DrydockAudit> rows)
    {
        var shipOwnersTask = _store.GetShipHolders(rows.Where(r => r.ShipGuid != null).Select(r => r.ShipGuid!.Value));
        var berthOwnersTask = _store.GetBerthOwners(rows.Where(r => r.ShipGuid == null && r.BerthId != null).Select(r => r.BerthId!.Value));
        await Task.WhenAll(shipOwnersTask, berthOwnersTask);

        var shipOwners = await shipOwnersTask;
        var berthOwners = await berthOwnersTask;

        var owners = new Dictionary<long, Guid?>();
        var ids = new HashSet<Guid>();
        foreach (var row in rows)
        {
            Guid? owner = null;
            if (row.ShipGuid is { } ship && shipOwners.TryGetValue(ship, out var holder))
                owner = holder.OwnerUserId;
            else if (row.ShipGuid == null && row.BerthId is { } berth && berthOwners.TryGetValue(berth, out var berthOwner))
                owner = berthOwner;

            owner ??= row.SubjectUserId ?? row.ActorUserId;
            owners[row.Id] = owner;

            if (owner is { } o)
                ids.Add(o);
            if (row.ActorUserId is { } actor)
                ids.Add(actor);
            if (row.SubjectUserId is { } subject)
                ids.Add(subject);
        }

        var names = await ResolveNames(ids);

        return rows.Select(a =>
        {
            var owner = owners.GetValueOrDefault(a.Id);
            var holder = a.ShipGuid is { } ship ? shipOwners.GetValueOrDefault(ship) : null;
            return new DrydockAdminAuditDto(
                a.Id,
                a.CreatedAt,
                a.Action.ToString(),
                a.ActorUserId,
                a.ActorUserId is { } actor ? names.GetValueOrDefault(actor) : null,
                a.SubjectUserId,
                a.SubjectUserId is { } subject ? names.GetValueOrDefault(subject) : null,
                a.Revision,
                a.BerthId,
                a.RoundId,
                a.Reason,
                a.ShipName,
                a.ShipGuid,
                owner,
                owner is { } o ? names.GetValueOrDefault(o) : null,
                holder != null,
                holder?.CharacterIndex,
                holder?.CharacterName);
        }).ToList();
    }

    private static DrydockAdminCharacterDto ToCharacterDto(DrydockCharacterRow c)
    {
        return new DrydockAdminCharacterDto(c.Slot, c.Name, c.ShipCount, c.Deleted);
    }

    private static List<DrydockAdminBerthDto> ToBerthDtos(List<DrydockBerthSlot> berths)
    {
        return berths.Select(slot => new DrydockAdminBerthDto(
            slot.Berth.BerthId,
            slot.Berth.MaxSizeClass,
            slot.Berth.Kind.ToString(),
            slot.Berth.PricePaid,
            slot.Occupant?.ShipGuid,
            slot.Occupant?.ShipName,
            slot.Occupant?.SizeClass,
            slot.Occupant?.State.ToString(),
            slot.Occupant?.CharacterIndex)).ToList();
    }

    private static DrydockAdminShipDto ToDto(DrydockShip ship, Dictionary<Guid, string> names, HashSet<Guid> live, DrydockTransfer? escrow, int? lastSalePrice)
    {
        return new DrydockAdminShipDto(
            ship.ShipGuid,
            ship.ShipName,
            ship.OwnerUserId,
            names.GetValueOrDefault(ship.OwnerUserId),
            ship.State.ToString(),
            ship.SizeClass,
            ship.VesselProto,
            ship.BerthId,
            ship.LastBerthId,
            ship.CheckedOutRoundId,
            ship.StateChangedAt,
            ship.CurrentRevision,
            live.Contains(ship.ShipGuid),
            escrow?.ExpiresAt,
            ship.ImpoundFee,
            ship.ImpoundReason,
            ship.ImpoundRedeemable,
            lastSalePrice,
            ship.CharacterIndex);
    }

    private async Task<Dictionary<Guid, string>> ResolveNames(HashSet<Guid> ids)
    {
        var names = new Dictionary<Guid, string>();
        var missing = new List<Guid>();

        foreach (var id in ids)
        {
            if (_players.TryGetSessionById(new NetUserId(id), out var session))
                names[id] = session.Name;
            else
                missing.Add(id);
        }

        if (missing.Count > 0)
        {
            foreach (var (id, name) in await _store.GetPlayerNames(missing))
                names[id] = name;
        }

        return names;
    }
}
