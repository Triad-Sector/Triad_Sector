using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._Eclipse.NPC.Abilities.Effects;

// Uses a targeted action on the target.
public sealed partial class ActionEffect : NPCAbilityEffect
{
    [DataField(required: true)]
    public EntProtoId<TargetActionComponent> Action;

    private EntityUid? _actionEnt;

    public override bool Execute(NPCAbilityContext ctx, IEntityManager entMan)
    {
        var actions = entMan.System<SharedActionsSystem>();

        _actionEnt ??= actions.AddAction(ctx.User, Action);

        if (actions.GetAction(_actionEnt, logError: false) is not { } action || !actions.ValidAction(action))
            return false;

        if (!actions.SetEventTarget(action, ctx.Target))
            return false;

        actions.PerformAction(ctx.User, action, predicted: false);
        return true;
    }
}
