using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.Praystation;

[Serializable, NetSerializable]
public enum InterviewStep
{
    Ask, Waiting, Pickup, Equip, Install, Breaker, Checking, Credit, Reopen
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class InterviewGuideComponent : Component
{
    public override bool SendOnlyToOwner => true;

    [AutoNetworkedField] public InterviewStep Step;
    [AutoNetworkedField] public EntityUid? Target;
}
