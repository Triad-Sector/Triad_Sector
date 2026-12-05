using System.Linq;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Systems;
using Content.Server.NPC.HTN;
using Content.Shared.NPC;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Database;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Physics;
using Robust.Server.Audio;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Eclipse.NPC.Abilities;

// Fires NPC secondary abilities at the HTN target when their gates pass.
public sealed class NPCAbilitySystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private AudioSystem _audio = default!;

    private EntityQuery<NpcFactionMemberComponent> _factionQuery;
    private EntityQuery<NPCAbilitiesComponent> _abilitiesQuery;
    private readonly HashSet<Entity<NpcFactionMemberComponent>> _allySet = new();

    private static readonly TimeSpan Never = TimeSpan.MaxValue;

    private static readonly TimeSpan StaleWindup = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan NoTargetRecheck = TimeSpan.FromSeconds(1);

    public override void Initialize()
    {
        base.Initialize();
        _factionQuery = GetEntityQuery<NpcFactionMemberComponent>();
        _abilitiesQuery = GetEntityQuery<NPCAbilitiesComponent>();

        SubscribeLocalEvent<NPCAbilitiesComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NPCAbilitiesComponent, MobStateChangedEvent>(OnMobStateChanged);
    }

    // Knocked out or dead NPCs are skipped and lose their windup.
    private void OnMobStateChanged(Entity<NPCAbilitiesComponent> ent, ref MobStateChangedEvent args)
    {
        ent.Comp.Incapacitated = args.NewMobState != MobState.Alive;

        if (ent.Comp.Incapacitated)
            CancelPending(ent.Comp, refund: false);
    }

    // Stagger first checks so a squad doesn't check on the same tick.
    private void OnMapInit(Entity<NPCAbilitiesComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextCheck = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0f, Interval(ent.Comp)));
    }

    // Ranged combat holds fire during a windup.
    public bool IsWindingUp(EntityUid uid)
    {
        return _abilitiesQuery.TryComp(uid, out var comp) && comp.PendingAbility != null;
    }

    private static float Interval(NPCAbilitiesComponent comp) => Math.Max(comp.CheckInterval, 0.05f);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;

        // Awake means a living, non-ghost player is in range.
        var query = EntityQueryEnumerator<NPCAbilitiesComponent, ActiveNPCComponent, HTNComponent>();
        while (query.MoveNext(out var uid, out var comp, out _, out var htn))
        {
            if (comp.Incapacitated || curTime < comp.NextCheck)
                continue;

            CheckNpc((uid, comp), htn, curTime);
        }
    }

    private void CheckNpc(Entity<NPCAbilitiesComponent> ent, HTNComponent htn, TimeSpan curTime)
    {
        var (uid, comp) = ent;

        if (comp.PendingAbility is { } pending)
        {
            // Windup left over from an earlier fight.
            if (curTime > comp.WindupEnd + StaleWindup)
            {
                CancelPending(comp, refund: true);
            }
            else if (curTime >= comp.WindupEnd)
            {
                FinishPending((uid, comp), pending);
                comp.NextCheck = curTime + TimeSpan.FromSeconds(Interval(comp));
            }
            else
            {
                comp.NextCheck = comp.WindupEnd;
            }

            return;
        }

        comp.NextCheck = TryStartAbility(ent, htn, curTime);
    }

    // Values shared by every ability on the same target in one check.
    private struct CheckCache
    {
        public EntityUid Target;
        public bool Valid;
        public bool TargetCrit;
        public MapCoordinates UserPos;
        public MapCoordinates TargetPos;
        public float Distance;
        public float? Health;
        public bool? LOS;
    }

    // Starts the first ready ability and returns when to check next.
    private TimeSpan TryStartAbility(Entity<NPCAbilitiesComponent> ent, HTNComponent htn, TimeSpan curTime)
    {
        var comp = ent.Comp;
        var retry = curTime + TimeSpan.FromSeconds(Interval(comp));
        var next = Never;
        var cache = new CheckCache();

        for (var i = 0; i < comp.Abilities.Count; i++)
        {
            var ability = comp.Abilities[i];

            if (ability.Charges is <= 0)
                continue;

            // On cooldown: sleep until it ends.
            if (curTime < ability.NextUse)
            {
                next = Min(next, ability.NextUse);
                continue;
            }

            if (!htn.Blackboard.TryGetValue<EntityUid>(ability.TargetKey, out var target, EntityManager))
            {
                // Moving without a target, e.g. wandering.
                next = Min(next, curTime + NoTargetRecheck);
                continue;
            }

            if (comp.LastTarget != target)
            {
                comp.LastTarget = target;
                comp.TargetSince = curTime;
            }

            var ready = comp.TargetSince + ability.InitialCooldown;
            if (curTime < ready)
            {
                next = Min(next, ready);
                continue;
            }

            if (!PositionalGatesPass(ent, ability, target, ref cache))
            {
                next = Min(next, retry);
                continue;
            }

            if (ability.Chance < 1f && !_random.Prob(ability.Chance))
            {
                next = Min(next, retry);
                continue;
            }

            Start(ent, i, ability, target, curTime);
            return comp.PendingAbility != null ? comp.WindupEnd : retry;
        }

        return next;
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    // Cheapest checks first.
    private bool PositionalGatesPass(Entity<NPCAbilitiesComponent> ent, NPCAbility ability, EntityUid target, ref CheckCache cache)
    {
        if (cache.Target != target)
        {
            cache = new CheckCache { Target = target };

            if (!Deleted(target) && !_mobState.IsDead(target))
            {
                cache.UserPos = _transform.GetMapCoordinates(ent.Owner);
                cache.TargetPos = _transform.GetMapCoordinates(target);
                cache.Valid = cache.UserPos.MapId == cache.TargetPos.MapId && cache.UserPos.MapId != MapId.Nullspace;
                cache.TargetCrit = _mobState.IsCritical(target);
                cache.Distance = (cache.TargetPos.Position - cache.UserPos.Position).Length();
            }
        }

        if (!cache.Valid)
            return false;

        if (!ability.AllowCritTarget && cache.TargetCrit)
            return false;

        if (cache.Distance < ability.MinRange || cache.Distance > ability.MaxRange)
            return false;

        if (ability.SelfHealthBelow is { } healthBelow)
        {
            cache.Health ??= HealthFraction(ent.Owner);
            if (cache.Health >= healthBelow)
                return false;
        }

        if (ability.AvoidAlliesRadius > 0f && AnyAllyNear(ent.Owner, cache.UserPos, cache.TargetPos, ability.AvoidAlliesRadius))
            return false;

        if (ability.RequireLOS)
        {
            if (cache.LOS == null)
                cache.LOS = _interaction.InRangeUnobstructed(ent.Owner, target, cache.Distance + 0.5f, CollisionGroup.Opaque);

            if (cache.LOS == false)
                return false;
        }

        if (ability.MinTargets > 1 &&
            CountHostilesNear(ent.Owner, target, cache.TargetPos, ability.TargetClusterRadius, ability.MaxRange) < ability.MinTargets)
        {
            return false;
        }

        return true;
    }

    private void Start(Entity<NPCAbilitiesComponent> ent, int index, NPCAbility ability, EntityUid target, TimeSpan curTime)
    {
        ability.NextUse = curTime + ability.Cooldown;
        if (ability.Charges != null)
            ability.Charges--;

        if (ability.Say is { } say)
            _chat.TrySendInGameICMessage(ent.Owner, Loc.GetString(say), InGameICChatType.Speak, hideChat: false, hideLog: true);

        if (ability.Sound != null)
            _audio.PlayPvs(ability.Sound, ent.Owner);

        if (ability.Windup > TimeSpan.Zero)
        {
            ent.Comp.PendingAbility = index;
            ent.Comp.PendingTarget = target;
            ent.Comp.WindupEnd = curTime + ability.Windup;
            return;
        }

        Execute(ent, ability, target);
    }

    private void FinishPending(Entity<NPCAbilitiesComponent> ent, int index)
    {
        var target = ent.Comp.PendingTarget;
        ent.Comp.PendingAbility = null;
        ent.Comp.PendingTarget = null;

        if (index >= ent.Comp.Abilities.Count)
            return;

        var ability = ent.Comp.Abilities[index];

        if (target is not { } t || Deleted(t) || _mobState.IsDead(t))
        {
            Refund(ability);
            return;
        }

        Execute(ent, ability, t);
    }

    private void Execute(Entity<NPCAbilitiesComponent> ent, NPCAbility ability, EntityUid target)
    {
        var ctx = new NPCAbilityContext(ent.Owner, target, _transform.GetMapCoordinates(target), ability.AvoidAlliesRadius);

        if (!ability.Effect.Execute(ctx, EntityManager))
        {
            Refund(ability);
            return;
        }

        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(ent.Owner):user} used NPC ability {ability.Id} on {ToPrettyString(target):target}");
    }

    private void CancelPending(NPCAbilitiesComponent comp, bool refund)
    {
        if (comp.PendingAbility is { } index && refund && index < comp.Abilities.Count)
            Refund(comp.Abilities[index]);

        comp.PendingAbility = null;
        comp.PendingTarget = null;
    }

    private void Refund(NPCAbility ability)
    {
        ability.NextUse = TimeSpan.Zero;
        if (ability.Charges != null)
            ability.Charges++;
    }

    // 1 unhurt, 0 at crit.
    private float HealthFraction(EntityUid uid)
    {
        if (!TryComp<DamageableComponent>(uid, out var damageable) ||
            !_thresholds.TryGetThresholdForState(uid, MobState.Critical, out var crit) ||
            crit <= 0)
        {
            return 1f;
        }

        return Math.Clamp(1f - damageable.TotalDamage.Float() / crit.Value.Float(), 0f, 1f);
    }

    // The user counts as an ally too.
    public bool IsAllyNear(EntityUid user, MapCoordinates point, float radius)
    {
        return radius > 0f && AnyAllyNear(user, _transform.GetMapCoordinates(user), point, radius);
    }

    private bool AnyAllyNear(EntityUid user, MapCoordinates userPos, MapCoordinates point, float radius)
    {
        if (userPos.MapId == point.MapId && (userPos.Position - point.Position).LengthSquared() <= radius * radius)
            return true;

        if (!_factionQuery.TryComp(user, out var userFaction))
            return false;

        _allySet.Clear();
        _lookup.GetEntitiesInRange(point, radius, _allySet);
        foreach (var ally in _allySet)
        {
            if (ally.Owner == user || !_mobState.IsAlive(ally.Owner))
                continue;

            if (_faction.IsEntityFriendly((user, userFaction), (ally.Owner, ally.Comp)))
                return true;
        }

        return false;
    }

    private int CountHostilesNear(EntityUid user, EntityUid target, MapCoordinates point, float radius, float maxRange)
    {
        var count = 1;

        foreach (var hostile in _faction.GetNearbyHostiles(user, maxRange + radius))
        {
            if (hostile == target || !_mobState.IsAlive(hostile))
                continue;

            var pos = _transform.GetMapCoordinates(hostile);
            if (pos.MapId == point.MapId && (pos.Position - point.Position).Length() <= radius)
                count++;
        }

        return count;
    }
}
