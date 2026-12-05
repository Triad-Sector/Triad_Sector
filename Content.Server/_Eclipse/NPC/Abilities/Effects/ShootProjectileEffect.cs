using Content.Server._Eclipse.NPC.Accuracy;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Server.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Eclipse.NPC.Abilities.Effects;

// Fires a projectile separate from the main gun.
public sealed partial class ShootProjectileEffect : NPCAbilityEffect
{
    [DataField(required: true)]
    public EntProtoId Proto;

    [DataField]
    public int Count = 1;

    [DataField]
    public float Spread;

    [DataField]
    public float Speed = 20f;

    [DataField]
    public SoundSpecifier? Sound;

    public override bool Execute(NPCAbilityContext ctx, IEntityManager entMan)
    {
        var xformSys = entMan.System<SharedTransformSystem>();
        var gun = entMan.System<SharedGunSystem>();
        var physics = entMan.System<SharedPhysicsSystem>();
        var random = IoCManager.Resolve<IRobustRandom>();

        if (!entMan.TryGetComponent<TransformComponent>(ctx.User, out var userXform))
            return false;

        var direction = ctx.TargetCoordinates.Position - xformSys.GetWorldPosition(userXform);
        if (direction.LengthSquared() <= 0f)
            return false;

        var userVelocity = physics.GetMapLinearVelocity(ctx.User);
        // Widen by NPC accuracy.
        var spread = Spread * entMan.System<NPCAccuracySystem>().GetAbilityErrorMultiplier(ctx.User, ctx.Target, ctx.TargetCoordinates);
        var halfSpread = Angle.FromDegrees(spread / 2f);

        for (var i = 0; i < Math.Max(1, Count); i++)
        {
            var offset = spread > 0f
                ? new Angle(random.NextDouble(-halfSpread.Theta, halfSpread.Theta))
                : Angle.Zero;

            var projectile = entMan.SpawnAtPosition(Proto, userXform.Coordinates);
            gun.ShootProjectile(projectile, offset.RotateVec(direction), userVelocity, ctx.User, ctx.User, Speed);
        }

        if (Sound != null)
            entMan.System<AudioSystem>().PlayPvs(Sound, ctx.User);

        return true;
    }
}
