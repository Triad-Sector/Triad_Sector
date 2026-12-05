using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._Eclipse.NPC.Abilities.Effects;

// Swings a weapon kept in a hidden container, e.g. a knife.
public sealed partial class MeleeWithItemEffect : NPCAbilityEffect
{
    public const string ContainerId = "eclipse-npc-ability-melee";

    [DataField(required: true)]
    public EntProtoId Item;

    [DataField]
    public bool Activate = true;

    private EntityUid? _weapon;

    public override bool Execute(NPCAbilityContext ctx, IEntityManager entMan)
    {
        if (_weapon == null || entMan.Deleted(_weapon))
        {
            var containers = entMan.System<SharedContainerSystem>();
            containers.EnsureContainer<Container>(ctx.User, ContainerId);

            if (!entMan.TrySpawnInContainer(Item, ctx.User, ContainerId, out var spawned))
                return false;

            _weapon = spawned;

            if (Activate && entMan.TryGetComponent<ItemToggleComponent>(spawned, out var toggle))
                entMan.System<ItemToggleSystem>().TryActivate((spawned.Value, toggle), ctx.User, predicted: false);
        }

        if (!entMan.TryGetComponent<MeleeWeaponComponent>(_weapon, out var melee))
            return false;

        return entMan.System<SharedMeleeWeaponSystem>().AttemptLightAttack(ctx.User, _weapon.Value, melee, ctx.Target);
    }
}
