namespace Content.Server._Eclipse.NPC.Abilities.Effects;

[ImplicitDataDefinitionForInheritors]
public abstract partial class NPCAbilityEffect
{
    // Return false to refund the use.
    public abstract bool Execute(NPCAbilityContext ctx, IEntityManager entMan);
}
