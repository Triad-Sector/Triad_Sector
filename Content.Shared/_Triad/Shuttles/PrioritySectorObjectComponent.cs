using Robust.Shared.GameStates;

namespace Content.Shared._Triad.Shuttles;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PrioritySectorObjectComponent : Component
{
    /// <summary>
    ///     Higher priorities show higher in the list
    /// <summary>
    [DataField, AutoNetworkedField]
    public int Priority = 0;
}
