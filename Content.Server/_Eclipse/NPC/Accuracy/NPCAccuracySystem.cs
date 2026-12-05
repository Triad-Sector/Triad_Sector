using System.Numerics;
using Content.Shared._Eclipse.CCVar;
using Content.Shared._Eclipse.NPC;
using Content.Shared.Chemistry.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Eclipse.NPC.Accuracy;

// Applies NPC accuracy to gunfire and ability throws.
public sealed class NPCAccuracySystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;

    private EntityQuery<NPCAccuracyComponent> _query;
    private EntityQuery<PhysicsComponent> _physicsQuery;
    private readonly HashSet<Entity<SmokeComponent>> _smoke = new();

    private const float ShooterMovingSpeed = 0.5f;

    private const float SmokeRadius = 0.5f;

    private float _globalScale = 1f;

    public override void Initialize()
    {
        base.Initialize();

        _query = GetEntityQuery<NPCAccuracyComponent>();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();

        SubscribeLocalEvent<NPCAccuracyComponent, MapInitEvent>(OnMapInit);
        Subs.CVar(_cfg, EclipseCVars.NpcAccuracyScale, value => _globalScale = Math.Max(0f, value), true);
    }

    private void OnMapInit(Entity<NPCAccuracyComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.Preset is { } preset && _proto.TryIndex(preset, out var proto))
            ent.Comp.Values = proto.Values;
    }

    public float GetLeadAccuracy(EntityUid shooter)
    {
        return _query.TryComp(shooter, out var comp) ? comp.Values.LeadAccuracy : 1f;
    }

    public float GetReactionTime(EntityUid shooter, float fallback)
    {
        return _query.TryComp(shooter, out var comp) && comp.Values.ReactionTime is { } time ? time : fallback;
    }

    public Angle GetFacingTolerance(EntityUid shooter, Angle fallback)
    {
        return _query.TryComp(shooter, out var comp) && comp.Values.FacingTolerance is { } degrees
            ? Angle.FromDegrees(degrees)
            : fallback;
    }

    public void ResetSettle(EntityUid shooter)
    {
        if (_query.TryComp(shooter, out var comp))
            comp.SettleTarget = null;
    }

    // Called once per shot. False if the NPC has no accuracy component.
    public bool TryApplyShotError(EntityUid shooter, EntityUid target, MapId map, Vector2 shooterPos, Vector2 targetPos, float distance, ref Vector2 aim)
    {
        if (!_query.TryComp(shooter, out var comp) || _globalScale <= 0f)
            return false;

        var v = comp.Values;
        var curTime = _timing.CurTime;

        if (comp.SettleTarget != target)
        {
            comp.SettleTarget = target;
            comp.SettleStart = curTime;
        }

        var spread = v.AimSpread;
        // Aim tightens the longer the target stays in sight.
        if (v.SettleTime > 0f && v.InitialSpread is { } initial)
        {
            var t = Math.Clamp((float) (curTime - comp.SettleStart).TotalSeconds / v.SettleTime, 0f, 1f);
            spread = initial + (v.AimSpread - initial) * t;
        }

        spread += v.SpreadPerTile * Math.Max(0f, distance - v.SpreadFreeRange);
        spread *= SituationalMultiplier(shooter, target, new MapCoordinates(targetPos, map), v) * _globalScale;

        var dir = aim - shooterPos;
        if (dir.LengthSquared() <= 0f)
            return false;

        // Deliberate miss to one side.
        if (v.MissChance > 0f && _random.Prob(Math.Clamp(v.MissChance * _globalScale, 0f, 1f)))
        {
            var side = Vector2.Normalize(new Vector2(-dir.Y, dir.X)) * _random.NextFloat(v.MissMin, v.MissMax);
            aim += _random.Prob(0.5f) ? side : -side;
            dir = aim - shooterPos;
        }

        if (spread > 0f)
        {
            var half = MathHelper.DegreesToRadians(spread / 2f);
            dir = new Angle(_random.NextFloat(-half, half)).RotateVec(dir);
        }

        aim = shooterPos + dir;
        return true;
    }

    // Multiplier for throw error and ability projectile spread.
    public float GetAbilityErrorMultiplier(EntityUid user, EntityUid target, MapCoordinates targetPos)
    {
        if (!_query.TryComp(user, out var comp))
            return _globalScale;

        return SituationalMultiplier(user, target, targetPos, comp.Values) * _globalScale;
    }

    // Moving shooter, fast target and smoke make aim worse.
    private float SituationalMultiplier(EntityUid shooter, EntityUid target, MapCoordinates targetPos, NPCAccuracyValues v)
    {
        var multiplier = 1f;

        if (v.ShooterMovingMultiplier != 1f &&
            _physicsQuery.TryComp(shooter, out var shooterBody) &&
            shooterBody.LinearVelocity.LengthSquared() > ShooterMovingSpeed * ShooterMovingSpeed)
        {
            multiplier *= v.ShooterMovingMultiplier;
        }

        if (v.TargetMovingMultiplier != 1f &&
            _physicsQuery.TryComp(target, out var targetBody) &&
            targetBody.LinearVelocity.LengthSquared() > v.TargetMovingSpeed * v.TargetMovingSpeed)
        {
            multiplier *= v.TargetMovingMultiplier;
        }

        if (v.SmokeMultiplier != 1f && targetPos.MapId != MapId.Nullspace)
        {
            _smoke.Clear();
            _lookup.GetEntitiesInRange(targetPos, SmokeRadius, _smoke);
            if (_smoke.Count > 0)
                multiplier *= v.SmokeMultiplier;
        }

        return multiplier;
    }
}
