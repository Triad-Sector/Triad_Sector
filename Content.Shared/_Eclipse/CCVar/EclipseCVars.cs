using Robust.Shared.Configuration;

namespace Content.Shared._Eclipse.CCVar;

[CVarDefs]
public sealed partial class EclipseCVars
{
    // Server-wide multiplier on NPC aim error. 0 = perfect aim.
    public static readonly CVarDef<float> NpcAccuracyScale =
        CVarDef.Create("eclipse.npc.accuracy_scale", 1f, CVar.SERVERONLY);
}
