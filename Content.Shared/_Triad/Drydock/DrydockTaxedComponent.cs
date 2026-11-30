namespace Content.Shared._Triad.Drydock;

/// <summary>
/// Every entity with this component is considered when calcuating the tax that should be used when retrieving a ship.
/// </summary>
[RegisterComponent]
public sealed partial class DrydockTaxedComponent : Component
{
    /// <summary>
    /// The base amount of this taxed item. Added together for items in a stack.
    /// </summary>
    [DataField]
    public int Amount = 0;

    /// <summary>
    /// The tax ID of this item, used for knowing which items are 'similar' to it.
    /// </summary>
    [DataField]
    public string TaxId = "Default";

    /// <summary>
    /// Should this stack exponentially with other similarly taxed items?
    /// </summary>
    [DataField]
    public bool StackWithOthers = false;
}
