using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared.Praystation;

[Serializable, NetSerializable]
public sealed class InterviewCreditMessage(bool share) : EuiMessageBase
{
    public bool Share { get; } = share;
}
