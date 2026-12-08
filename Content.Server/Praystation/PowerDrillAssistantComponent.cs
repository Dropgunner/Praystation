using Robust.Shared.GameObjects;

namespace Content.Server.Praystation;

/// <summary>Runtime-only state for the scripted Assistant in a private engineering drill.</summary>
[RegisterComponent, Access(typeof(PowerDrillSystem))]
public sealed partial class PowerDrillAssistantComponent : Component
{
    public EntityUid Engineer;
    public EntityUid Bulb;
    public TimeSpan? DropAt;
    public bool Released;
}
