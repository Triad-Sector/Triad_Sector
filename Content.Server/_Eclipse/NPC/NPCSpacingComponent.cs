namespace Content.Server._Eclipse.NPC;

// Keeps NPCs of the same faction spread out.
[RegisterComponent]
public sealed partial class NPCSpacingComponent : Component
{
    [DataField]
    public float Radius = 1.5f;

    // Push strength, 0 to 1. Vanilla uses 0.25.
    [DataField]
    public float Weight = 0.6f;

    // Also space from allies standing still or moving the other way.
    [DataField]
    public bool IncludeStationary = true;

    // Spacing only applies while this blackboard key holds a target.
    [DataField]
    public string TargetKey = "Target";
}
