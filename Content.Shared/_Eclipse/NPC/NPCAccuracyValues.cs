namespace Content.Shared._Eclipse.NPC;

// NPC accuracy settings. Defaults keep the old perfect aim.
[DataDefinition]
public sealed partial class NPCAccuracyValues
{
    // Degrees, full cone.
    [DataField]
    public float AimSpread;

    // Extra degrees per tile past SpreadFreeRange.
    [DataField]
    public float SpreadPerTile;

    [DataField]
    public float SpreadFreeRange = 3f;

    // 1 = perfect lead, 0 = shoots where the target is now.
    [DataField]
    public float LeadAccuracy = 1f;

    // Chance to miss to the side by MissMin to MissMax tiles.
    [DataField]
    public float MissChance;

    [DataField]
    public float MissMin = 0.75f;

    [DataField]
    public float MissMax = 1.5f;

    // Spread goes from InitialSpread to AimSpread over this many seconds on one target.
    [DataField]
    public float SettleTime;

    [DataField]
    public float? InitialSpread;

    // Null keeps the combat defaults.
    [DataField]
    public float? ReactionTime;

    [DataField]
    public float? FacingTolerance;

    // Spread multipliers.
    [DataField]
    public float ShooterMovingMultiplier = 1.5f;

    [DataField]
    public float TargetMovingMultiplier = 1.25f;

    [DataField]
    public float TargetMovingSpeed = 3f;

    [DataField]
    public float SmokeMultiplier = 3f;
}
