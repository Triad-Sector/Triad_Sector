namespace Content.Shared._Eclipse.NPC;

// Shots from this entity pass through its faction friends.
[RegisterComponent, Access(typeof(FactionIFFSystem))]
public sealed partial class FactionIFFComponent : Component
{
    [DataField]
    public bool Enabled = true;
}
