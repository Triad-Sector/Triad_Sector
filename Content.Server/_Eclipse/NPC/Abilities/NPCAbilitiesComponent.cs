using Content.Server._Eclipse.NPC.Abilities.Effects;
using Robust.Shared.Audio;
using Robust.Shared.Map;

namespace Content.Server._Eclipse.NPC.Abilities;

// Secondary abilities for HTN NPCs. List order is priority.
[RegisterComponent, Access(typeof(NPCAbilitySystem))]
public sealed partial class NPCAbilitiesComponent : Component
{
    [DataField(required: true)]
    public List<NPCAbility> Abilities = new();

    [DataField]
    public float CheckInterval = 0.25f;

    // Runtime state.
    [ViewVariables]
    public TimeSpan NextCheck;

    [ViewVariables]
    public bool Incapacitated;

    [ViewVariables]
    public EntityUid? LastTarget;

    [ViewVariables]
    public TimeSpan TargetSince;

    [ViewVariables]
    public int? PendingAbility;

    [ViewVariables]
    public EntityUid? PendingTarget;

    [ViewVariables]
    public TimeSpan WindupEnd;
}

// One ability: gates, telegraph and effect.
[DataDefinition]
public sealed partial class NPCAbility
{
    [DataField]
    public string Id = "Ability";

    [DataField(required: true)]
    public NPCAbilityEffect Effect = default!;

    // Gates.
    [DataField]
    public float MinRange;

    [DataField]
    public float MaxRange = 10f;

    [DataField]
    public bool RequireLOS = true;

    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(10);

    [DataField]
    public TimeSpan InitialCooldown = TimeSpan.FromSeconds(3);

    [DataField]
    public float Chance = 1f;

    [DataField]
    public int? Charges;

    // Skip if an ally is this close to the target.
    [DataField]
    public float AvoidAlliesRadius;

    [DataField]
    public int MinTargets = 1;

    [DataField]
    public float TargetClusterRadius = 2.5f;

    // Only use when own health fraction is below this.
    [DataField]
    public float? SelfHealthBelow;

    [DataField]
    public bool AllowCritTarget;

    [DataField]
    public string TargetKey = "Target";

    // Telegraph: hold fire this long, with an optional bark and sound.
    [DataField]
    public TimeSpan Windup = TimeSpan.Zero;

    [DataField]
    public LocId? Say;

    [DataField]
    public SoundSpecifier? Sound;

    // Runtime state.
    [ViewVariables]
    public TimeSpan NextUse;
}

public readonly record struct NPCAbilityContext(EntityUid User, EntityUid Target, MapCoordinates TargetCoordinates, float AvoidAlliesRadius = 0f);
