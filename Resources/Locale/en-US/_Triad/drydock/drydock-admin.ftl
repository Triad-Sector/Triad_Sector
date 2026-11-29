# The drydock admin panel (drydockadmin). A timeline window, plus a window per ship and per
# player opened from its links. A tooltip says what the control does; a greyed verb's tooltip is
# the bare reason.

drydock-admin-title = Drydock Administration
drydock-admin-flavor-left = SKR-OS Drydock Administration
# The button on the Admin menu's Admin tab that opens the panel.
drydock-admin-button = Drydock
drydock-admin-loading = Loading…

# State names, used in a ship's status.
drydock-admin-chip-Stored = Stored
drydock-admin-chip-CheckedOut = Out
drydock-admin-chip-InEscrow = Escrow
drydock-admin-chip-Impounded = Impounded
drydock-admin-chip-Sold = Sold
drydock-admin-chip-Abandoned = Abandoned
drydock-admin-chip-Destroyed = Destroyed

# Also used by the drydock registry's ship cards.
drydock-admin-count = { $total ->
    [one] 1 match
   *[other] { $total } matches
}
drydock-admin-card-title = {$callsign} | {$name}
drydock-admin-card-owner = Owner:
drydock-admin-card-status = Status:

drydock-admin-page = Page {$page} of {$pages}
drydock-admin-prev = Prev
drydock-admin-next = Next
drydock-admin-refresh = Refresh
drydock-admin-pop-out = Pop out

# The timeline window's filters, laid out like the admin logs.
drydock-admin-filter-round = Round
drydock-admin-filter-round-all = All
drydock-admin-filter-round-any = All rounds
drydock-admin-filter-action = Action
drydock-admin-filter-all = Select all
drydock-admin-filter-none = Select none
drydock-admin-filter-saved = Saved
drydock-admin-filter-loaded = Loaded
drydock-admin-filter-sales = Sold / bought
drydock-admin-filter-transfers = Transfers
drydock-admin-filter-berths = Berths
drydock-admin-filter-impound = Impound
drydock-admin-filter-lost = Lost or stranded
drydock-admin-filter-admin = Admin actions
drydock-admin-filter-import = Import
drydock-admin-filter-other = Other
drydock-admin-filter-notes = Notes
drydock-admin-order-newest = Newest
drydock-admin-order-oldest = Oldest
drydock-admin-timeline-search-placeholder = Ship, player or character name, reason, or an id
drydock-admin-timeline-search-tooltip = Enter to search. Blue names open their own window.
drydock-admin-timeline-count = { $total ->
    [one] 1 entry
   *[other] { $total } entries
}
drydock-admin-timeline-system = system
drydock-admin-timeline-today = {$time} · today
drydock-admin-timeline-of = of
drydock-admin-timeline-revision = rev {$revision}
drydock-admin-timeline-empty = Nothing recorded.

drydock-admin-refused-tooltip = Sent by a modified client.

# The ship and player windows.
drydock-admin-ship-title = Ship: {$ship}
drydock-admin-ship-missing = This ship's record was deleted. Its timeline is still in the main window.
drydock-admin-player-title = Player: {$player}
drydock-admin-view-search-placeholder = Search this timeline
drydock-admin-player-search-placeholder = Character or ship name
drydock-admin-filter-every-character = Every character
drydock-admin-open-ship = Open this ship's window.
drydock-admin-tab-timeline = Timeline
drydock-admin-tab-berths = Berths

drydock-admin-detail-player = Player:
drydock-admin-detail-character = Character:
drydock-admin-detail-now = Now:
drydock-admin-now-berth = In berth #{$berth} · {$class}
drydock-admin-now-impound = Impound lot · fee {$fee}
drydock-admin-now-out = Out in round {$round}
drydock-admin-card-class = Class:
drydock-admin-detail-appraisal = Appraisal:
drydock-admin-detail-revision = Revision:

drydock-admin-status-berth = Berth {$berth}
drydock-admin-status-round = Round {$round}
drydock-admin-status-expires = Expires in {$minutes}m
drydock-admin-status-expired = Expired
drydock-admin-status-locked = Locked

drydock-admin-player-online = Online
drydock-admin-player-offline = Offline
drydock-admin-player-counts = { $ships ->
    [one] 1 ship
   *[other] { $ships } ships
} · { $berths ->
    [one] 1 berth
   *[other] { $berths } berths
}
drydock-admin-ships-none = No ships.
drydock-admin-character-shared = Shared (no character)
drydock-admin-character-deleted = Deleted character (slot {$slot})
drydock-admin-character-shared-tooltip = Ships with no character show for every character of this player.
drydock-admin-character-deleted-tooltip = These ships point at a character slot that no longer exists, so no character can see them. A new character made in that slot would take them over.
drydock-admin-live = Live this round

# Ship actions.
drydock-admin-impound = Impound…
drydock-admin-release = Release
drydock-admin-release-tooltip = Releases the ship from impound. No fee.
drydock-admin-restore-to = Restore to…
drydock-admin-restore-to-tooltip = Restores the ship to a chosen berth.
drydock-admin-restore-from-sale = Restore from sale…
drydock-admin-restore-from-sale-tooltip = Reverses the sale and restores the ship.
drydock-admin-cancel-offer = Cancel offer
drydock-admin-cancel-offer-tooltip = Withdraws the transfer offer.
drydock-admin-more = More ▾
drydock-admin-vacate = Vacate berth
drydock-admin-vacate-stored = a stored ship lives in its berth
drydock-admin-vacate-escrow = an escrow ship keeps its berth
drydock-admin-delete-ship = Delete ship record
drydock-admin-reason-placeholder = Reason
drydock-admin-reason-tooltip = Logged with the next action.
drydock-admin-move-character = Move to { $character }
drydock-admin-move-character-shared = Move to Shared (no character)
drydock-admin-move-character-terminal = the ship is gone
drydock-admin-revision-appraisal = appraisal {$value}
drydock-admin-promote = Promote revision {$revision}

# Every verb is always in the row; a greyed one carries the reason as its tooltip.
drydock-admin-impound-why-impounded = Already impounded.
drydock-admin-impound-why-escrow = Offer pending. Cancel it first.
drydock-admin-impound-why-terminal = Sold, destroyed or abandoned.
drydock-admin-release-why = Not impounded.
drydock-admin-restore-to-why-stored = Already stored.
drydock-admin-restore-to-why-escrow = Offer pending. Cancel it first.
drydock-admin-restore-to-why-sold = Sold. Use Restore from sale…
drydock-admin-restore-to-why-no-berths = Owner has no berths.
drydock-admin-restore-from-sale-why = Not sold.
drydock-admin-restore-from-sale-why-no-record = No sale on record.
drydock-admin-cancel-offer-why = No pending offer.

drydock-admin-escrow-lands = Lands in:
drydock-admin-escrow-lands-berth = Berth {$berth}
drydock-admin-escrow-lands-none = No free berth

# Notes are timeline rows: added, never edited.
drydock-admin-notes-count = Notes ({$count})
drydock-admin-notes-none = No notes yet.
drydock-admin-note-placeholder = Write a note…
drydock-admin-note-add = Add note
drydock-admin-note-legacy = Older note

# Berths.
drydock-admin-berths-count = {$total} berths, {$free} free
drydock-admin-grant-berth = Grant berth
drydock-admin-grant-berth-tooltip = Adds a free berth of the chosen class.
drydock-admin-berth-delete = Delete berth
drydock-admin-berth-restore-here = Restore here
drydock-admin-berth-move-here = Move here
drydock-admin-berth-occupied = occupied
drydock-admin-berth-too-small = too small
drydock-admin-berth-other-character = Holds another character's ship.
# An empty berth that is the unberthed ship's last: where Release puts it.
drydock-admin-berth-last = | Empty · {$ship}'s last berth

drydock-admin-sale-title = Restore {$ship} from sale
drydock-admin-sale-body = Sold for {$price} on {$at}.
drydock-admin-sale-take-back = Take the {$price} back
drydock-admin-sale-take-back-tooltip = Withdraws the sale price from the owner.
drydock-admin-sale-balance = Owner's balance: {$balance}
drydock-admin-sale-balance-unknown = Owner's balance could not be read.
drydock-admin-sale-berth = Berth
drydock-admin-sale-reason-placeholder = Reason (required when the money stays)
drydock-admin-sale-confirm = Restore
drydock-admin-sale-cancel = Cancel

# The impound dialog. The fee is a share of the appraisal; the credits beside the slider are what
# that share comes to, computed the way the server computes it.
drydock-admin-impound-title = Impound {$ship}
drydock-admin-impound-body = {$ship} goes to the impound lot. It holds no berth there.
drydock-admin-impound-fee = Fee
drydock-admin-impound-fee-note = of the {$appraisal} appraisal. 0% is free, 100% is the whole hull.
drydock-admin-impound-fee-note-live = of the {$appraisal} it last appraised at; a hull still in the world is appraised again as it is taken.
drydock-admin-impound-fee-note-unknown = No appraisal is on file for this ship, so any share comes to nothing.
drydock-admin-impound-reason = Reason
drydock-admin-impound-reason-placeholder = What the hull was taken for
drydock-admin-impound-reason-note = Shown to the owner.
drydock-admin-impound-redeemable = Owner can reclaim
drydock-admin-impound-redeemable-detail = · or abandon it instead
drydock-admin-impound-redeemable-note = Untick to hold the hull through an adjudication.
drydock-admin-impound-confirm = Impound
drydock-admin-impound-cancel = Cancel

# One label per audit action, so the timeline reads as prose instead of enum names.
drydock-admin-action-Store = Stored
drydock-admin-action-Retrieve = Retrieved
drydock-admin-action-Restore = Restored
drydock-admin-action-Transfer = Transferred
drydock-admin-action-Delete = Deleted
drydock-admin-action-Rebake = Re-baked
drydock-admin-action-Impound = Impounded
drydock-admin-action-ImpoundReleased = Released
drydock-admin-action-BerthPurchase = Berth purchased
drydock-admin-action-BerthSale = Berth sold
drydock-admin-action-BerthGrant = Berth granted
drydock-admin-action-BerthUpgrade = Berth upgraded
drydock-admin-action-BerthMove = Moved berth
drydock-admin-action-BerthDelete = Berth deleted
drydock-admin-action-Fallback = Fell back to an older revision
drydock-admin-action-AccessRefused = Access refused
drydock-admin-action-TransferOffered = Transfer offered
drydock-admin-action-TransferDeclined = Transfer declined
drydock-admin-action-TransferCancelled = Transfer withdrawn
drydock-admin-action-TransferExpired = Transfer expired
drydock-admin-action-ShipSold = Sold
drydock-admin-action-Renamed = Renamed
drydock-admin-action-SaleReversed = Sale reversed
drydock-admin-action-Imported = Imported
drydock-admin-action-ImpoundRedeemed = Reclaimed
drydock-admin-action-ShipAbandoned = Abandoned
drydock-admin-action-AbandonReversed = Abandon reversed
drydock-admin-action-ShipDestroyed = Written off
drydock-admin-action-ShipStranded = Sweep failed
drydock-admin-action-ClaimReleased = Retrieve failed, returned to storage
drydock-admin-action-RevisionPromoted = Revision promoted
drydock-admin-action-RevisionPinned = Revision pinned
drydock-admin-action-RevisionUnpinned = Revision unpinned
drydock-admin-action-DriftRefused = Retrieve refused, content missing
drydock-admin-action-StateSkipped = Retrieved with state skipped
drydock-admin-action-Note = Note
