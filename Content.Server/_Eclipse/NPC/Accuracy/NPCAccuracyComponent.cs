using Content.Shared._Eclipse.NPC;
using Robust.Shared.Prototypes;

namespace Content.Server._Eclipse.NPC.Accuracy;

// NPC shooter accuracy. A preset replaces Values at map init.
[RegisterComponent, Access(typeof(NPCAccuracySystem))]
public sealed partial class NPCAccuracyComponent : Component
{
    [DataField]
    public ProtoId<NPCAccuracyPresetPrototype>? Preset;

    [DataField]
    public NPCAccuracyValues Values = new();

    [ViewVariables]
    public EntityUid? SettleTarget;

    [ViewVariables]
    public TimeSpan SettleStart;
}
