using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Projectiles;
using Robust.Shared.Physics.Events;

namespace Content.Shared._Eclipse.NPC;

// Faction IFF: friendly bullets pass through allies.
public sealed class FactionIFFSystem : EntitySystem
{
    [Dependency] private NpcFactionSystem _faction = default!;

    private EntityQuery<FactionIFFComponent> _iffQuery;
    private EntityQuery<NpcFactionMemberComponent> _factionQuery;
    private EntityQuery<ProjectileComponent> _projectileQuery;

    public override void Initialize()
    {
        base.Initialize();

        _iffQuery = GetEntityQuery<FactionIFFComponent>();
        _factionQuery = GetEntityQuery<NpcFactionMemberComponent>();
        _projectileQuery = GetEntityQuery<ProjectileComponent>();

        // On the struck entity; SharedProjectileSystem owns the projectile side.
        SubscribeLocalEvent<NpcFactionMemberComponent, PreventCollideEvent>(OnFactionMemberPreventCollide);
    }

    private void OnFactionMemberPreventCollide(Entity<NpcFactionMemberComponent> ent, ref PreventCollideEvent args)
    {
        if (args.Cancelled || !_projectileQuery.TryComp(args.OtherEntity, out var projectile))
            return;

        if (ShouldPassThrough(projectile.Shooter, ent.Owner))
            args.Cancelled = true;
    }

    public bool ShouldPassThrough(EntityUid? shooter, EntityUid other)
    {
        return TryGetIFFShooter(shooter, out var shooterEnt) && IsFriendlyTo(shooterEnt, other);
    }

    // Resolve the shooter once, then call IsFriendlyTo per entity.
    public bool TryGetIFFShooter(EntityUid? shooter, out Entity<NpcFactionMemberComponent> shooterEnt)
    {
        shooterEnt = default;

        if (shooter is not { } shooterUid ||
            !_iffQuery.TryComp(shooterUid, out var iff) || !iff.Enabled ||
            !_factionQuery.TryComp(shooterUid, out var shooterFaction))
        {
            return false;
        }

        shooterEnt = (shooterUid, shooterFaction);
        return true;
    }

    public bool IsFriendlyTo(Entity<NpcFactionMemberComponent> shooter, EntityUid other)
    {
        return other != shooter.Owner &&
               _factionQuery.TryComp(other, out var otherFaction) &&
               _faction.IsEntityFriendly((shooter.Owner, shooter.Comp), (other, otherFaction));
    }
}
