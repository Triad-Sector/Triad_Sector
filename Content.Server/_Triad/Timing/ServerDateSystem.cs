using Content.Shared._DV.CCVars;
using Robust.Shared.Configuration;

namespace Content.Server._Triad.Timing;

public sealed partial class ServerDateSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!; // DeltaV

    private static int _yearOffset;
    public static DateTime ServerDate => DateTime.Today.AddYears(_yearOffset);

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_config, DCCVars.YearOffset, value => _yearOffset = value, true);
    }
}
