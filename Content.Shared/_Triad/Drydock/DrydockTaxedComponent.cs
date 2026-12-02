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
    /// The flat fee for this taxed item when above minmum threshold. If null, it will use the amount datafield instead, and will stack.
    /// </summary>
    [DataField]
    public int? FlatFee;

    [DataField]
    public int MinimumThreshold = 0;

    /// <summary>
    /// Used for denoting which items are grouped together.
    /// </summary>
    [DataField]
    public string TaxId = "Default";

    [DataField]
    public DrydockTaxType TaxType = DrydockTaxType.Default;
}

public enum DrydockTaxType : byte
{
    Default = 0,
    Hazard = 1,
    HazardousMaterial = 2,
    DangerousPowerSource = 3,
    ArmorDensity = 4,
    Explosive = 5
}
