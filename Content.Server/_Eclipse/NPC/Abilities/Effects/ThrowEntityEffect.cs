using System.Numerics;
using Content.Server._Eclipse.NPC.Accuracy;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Explosion.Components;
using Content.Shared.Throwing;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;

namespace Content.Server._Eclipse.NPC.Abilities.Effects;

// Throws an entity at the target, e.g. a frag grenade.
public sealed partial class ThrowEntityEffect : NPCAbilityEffect
{
    [DataField(required: true)]
    public EntProtoId Proto;

    [DataField]
    public bool Prime;

    [DataField]
    public float ThrowSpeed = 10f;

    [DataField]
    public float Inaccuracy;

    // Error that grows with distance, in degrees.
    [DataField]
    public float InaccuracyAngle;

    // Above 1 misses short or long more than sideways.
    [DataField]
    public float DepthErrorScale = 1.5f;

    [DataField]
    public ThrowErrorDistribution Distribution = ThrowErrorDistribution.Center;

    // Stop near the aim point instead of sliding past.
    [DataField]
    public bool CompensateFriction = true;

    [DataField]
    public bool Lead = true;

    [DataField]
    public float? DespawnAfter;

    public override bool Execute(NPCAbilityContext ctx, IEntityManager entMan)
    {
        var xformSys = entMan.System<SharedTransformSystem>();
        var random = IoCManager.Resolve<IRobustRandom>();

        if (!entMan.TryGetComponent<TransformComponent>(ctx.User, out var userXform))
            return false;

        var userPos = xformSys.GetWorldPosition(userXform);
        var aim = ctx.TargetCoordinates.Position;

        // Lead a moving target.
        if (Lead && ThrowSpeed > 0f && entMan.TryGetComponent<PhysicsComponent>(ctx.Target, out var targetBody))
            aim += targetBody.LinearVelocity * ((aim - userPos).Length() / ThrowSpeed);

        var radius = Math.Max(Inaccuracy, (aim - userPos).Length() * MathF.Tan(MathHelper.DegreesToRadians(InaccuracyAngle)));
        radius *= entMan.System<NPCAccuracySystem>().GetAbilityErrorMultiplier(ctx.User, ctx.Target, ctx.TargetCoordinates);

        if (radius > 0f)
            aim += RollError(random, aim - userPos, radius);

        // Re-check allies where it will actually land.
        var landing = new MapCoordinates(aim, ctx.TargetCoordinates.MapId);
        if (ctx.AvoidAlliesRadius > 0f && entMan.System<NPCAbilitySystem>().IsAllyNear(ctx.User, landing, ctx.AvoidAlliesRadius))
            return false;

        var thrown = entMan.SpawnAtPosition(Proto, userXform.Coordinates);

        if (DespawnAfter is { } lifetime)
            entMan.EnsureComponent<TimedDespawnComponent>(thrown).Lifetime = lifetime;

        if (Prime && entMan.TryGetComponent<OnUseTimerTriggerComponent>(thrown, out var timer))
            entMan.System<TriggerSystem>().StartTimer((thrown, timer), ctx.User);

        var aimCoords = xformSys.ToCoordinates(new MapCoordinates(aim, ctx.TargetCoordinates.MapId));
        entMan.System<ThrowingSystem>().TryThrow(thrown, aimCoords, ThrowSpeed, ctx.User, compensateFriction: CompensateFriction);
        return true;
    }

    private Vector2 RollError(IRobustRandom random, Vector2 throwDir, float radius)
    {
        var length = Distribution == ThrowErrorDistribution.Uniform
            ? radius * MathF.Sqrt(random.NextFloat())
            : random.NextFloat(0f, radius);

        var offset = random.NextAngle().RotateVec(new Vector2(length, 0f));

        if (DepthErrorScale == 1f || throwDir.LengthSquared() <= 0f)
            return offset;

        var along = Vector2.Normalize(throwDir);
        var depth = Vector2.Dot(offset, along);
        return offset + along * depth * (DepthErrorScale - 1f);
    }
}

public enum ThrowErrorDistribution : byte
{
    Center,

    Uniform,
}
