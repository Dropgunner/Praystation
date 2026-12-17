using Content.Server.Chat.Systems;
using Content.Server.Light.EntitySystems;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.NodeGroups;
using Content.Shared.ActionBlocker;
using Content.Shared.Chat;
using Content.Shared.CombatMode;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Content.Shared.Popups;
using Content.Shared.Praystation;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Praystation;

/// <summary>
/// An opt-in local playtest using an actual station breaker, powered light, and removable bulb.
/// The Assistant never operates the breaker or installs the bulb.
/// </summary>
public sealed partial class PowerDrillSystem : EntitySystem
{
    private static readonly EntProtoId AssistantPrototype = "PraystationPowerDrillAssistant";
    private static readonly TimeSpan HandoffTimeout = TimeSpan.FromSeconds(15);

    [Dependency] private ApcSystem _apc = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private PoweredLightSystem _lights = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;

    private EngineerPracticeSystem? _modelPractice;
    private System.Threading.Tasks.Task<HandoffResult>? _decision;
    private TimeSpan _expires;
    private bool _breakerOn;
    private EntityUid? _assistant;
    private EntityUid? _breaker;
    private EntityUid? _fixture;
    private bool _completed;

    public override void Initialize()
    {
        SubscribeLocalEvent<InterviewGuideComponent, PlayerLocalSpeech>(OnLocalSpeech);
        SubscribeLocalEvent<PowerDrillAssistantComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<PowerDrillAssistantComponent, InteractHandEvent>(OnHandoff);
        SubscribeLocalEvent<PowerDrillAssistantComponent, AfterInteractUsingEvent>(OnUnusedItem);
        SubscribeLocalEvent<RoundEndTextAppendEvent>(OnRoundEnd);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRestart);
    }

    public bool TryStartNearby(EntityUid engineer, out string? error)
    {
        if (_fixture != null)
        {
            error = "praystation-power-drill-already-started";
            return false;
        }

        var fixtures = _lookup.GetEntitiesInRange<PoweredLightComponent>(Transform(engineer).Coordinates,
            SharedInteractionSystem.InteractionRange);
        foreach (var (fixture, _) in fixtures)
        {
            if (TryStart(engineer, fixture, out _, out _))
            {
                error = null;
                return true;
            }
        }

        error = "praystation-power-drill-invalid-fixture";
        return false;
    }

    /// <summary>Starts at a working fixture so an unrelated power failure cannot count as this drill.</summary>
    public bool TryStart(EntityUid engineer, EntityUid fixture, out EntityUid assistant, out string? error,
        bool automaticHandoff = true, EngineerPracticeSystem? modelPractice = null, EntityUid? applicant = null)
    {
        assistant = default;
        if (_fixture != null)
        {
            error = "praystation-power-drill-already-started";
            return false;
        }

        if (!TryComp(fixture, out PoweredLightComponent? light)
            || !light.CurrentLit
            || !TryComp(fixture, out ApcPowerReceiverComponent? receiver)
            || receiver.Provider?.Net is not ApcNet { Apcs: [var apc] }
            || !apc.MainBreakerEnabled
            || !HasComp<PowerNetworkBatteryComponent>(apc.Owner)
            || !_interaction.InRangeUnobstructed(applicant ?? engineer, fixture)
            || !_interaction.InRangeUnobstructed(applicant ?? engineer, apc.Owner))
        {
            error = "praystation-power-drill-invalid-fixture";
            return false;
        }

        var breaker = apc.Owner;
        assistant = applicant ?? SpawnAttachedTo(AssistantPrototype, Transform(engineer).Coordinates);
        if (_lights.EjectBulb(fixture, assistant, light) is not { } bulb)
        {
            QueueDel(assistant);
            assistant = default;
            error = "praystation-power-drill-no-bulb";
            return false;
        }

        // EjectBulb can fall back to the floor. Abort the private board instead of allowing a free tube.
        if (modelPractice != null && !_hands.IsHolding(assistant, bulb))
        {
            QueueDel(assistant);
            assistant = default;
            error = "praystation-power-drill-no-bulb";
            return false;
        }

        var drill = AddComp<PowerDrillAssistantComponent>(assistant);
        drill.Engineer = engineer;
        drill.Bulb = bulb;
        _modelPractice = modelPractice;
        drill.DropAt = modelPractice == null && automaticHandoff ? _timing.CurTime + HandoffTimeout : null;
        _assistant = assistant;
        _breaker = breaker;
        _fixture = fixture;
        drill.Released = !_hands.IsHolding(assistant, bulb);

        _apc.ApcToggleBreaker(breaker, apc);
        if (applicant != null && Nearby(engineer, assistant))
            _conversationUntil = _timing.CurTime + TimeSpan.FromSeconds(25);
        Say(assistant, applicant != null ? "praystation-interview-spare" : modelPractice != null ? "praystation-joint-start" : drill.Released
            ? "praystation-power-drill-assistant-fallback"
            : "praystation-power-drill-assistant-start");
        error = null;
        return true;
    }

    // Only the private interview publishes a step. Read the actual drill, including out-of-order repairs.
    internal (InterviewStep, EntityUid?) InterviewProgress(EntityUid user)
    {
        if (_fixture is not { } fixture || _breaker is not { } breaker ||
            _assistant is not { } npc || !TryComp(npc, out PowerDrillAssistantComponent? drill))
            return (InterviewStep.Checking, null);

        if (_lights.GetBulb(fixture) != null)
            return Comp<ApcComponent>(breaker).MainBreakerEnabled
                ? (InterviewStep.Checking, null)
                : (InterviewStep.Breaker, breaker);
        if (_decision != null)
            return (InterviewStep.Waiting, null);
        if (_hands.IsHolding(npc, drill.Bulb))
            return (InterviewStep.Ask, !drill.Released && CanRequest(npc, drill, out _) ? npc : null);
        if (_hands.GetActiveItem(user) == drill.Bulb)
            return (InterviewStep.Install, fixture);
        if (!Exists(drill.Bulb) || (MetaData(drill.Bulb).Flags & MetaDataFlags.InContainer) != 0)
            return (InterviewStep.Equip, null);
        return (InterviewStep.Pickup, drill.Bulb);
    }

    private void OnExamine(Entity<PowerDrillAssistantComponent> ent, ref ExaminedEvent args)
    {
        var user = args.Examiner;
        if (user != ent.Comp.Engineer || ent.Owner != _assistant || ent.Comp.Released || _decision != null ||
            !CanRequest(ent.Owner, ent.Comp, out _) || _combat.IsInCombatMode(user) ||
            !_blocker.CanInteract(user, ent.Owner) || !_interaction.IsAccessible(user, ent.Owner) ||
            _hands.GetActiveHand(user) == null || _hands.GetActiveItem(user) != null ||
            _interaction.TryGetUsedEntity(user, out _))
            return;

        args.PushMarkup(Loc.GetString("praystation-joint-examine"));
    }

    // Only explain a missed request after the held item's normal interaction declined it.
    private void OnUnusedItem(Entity<PowerDrillAssistantComponent> ent, ref AfterInteractUsingEvent args)
    {
        if (args.Handled || !args.CanReach || ent.Owner != _assistant || ent.Comp.Released ||
            args.User != ent.Comp.Engineer || _decision != null ||
            _hands.GetActiveItem(args.User) != args.Used || !CanRequest(ent.Owner, ent.Comp, out _))
            return;

        _popup.PopupEntity(Loc.GetString("praystation-joint-hand-busy"), ent.Owner, args.User);
    }

    private void OnHandoff(Entity<PowerDrillAssistantComponent> ent, ref InteractHandEvent args)
    {
        var drill = ent.Comp;
        // Stock mob interactions may already have marked the click handled. The handoff is an
        // independent response and is still limited to the assigned Engineer in reach.
        if (drill.Released
            || args.User != drill.Engineer
            || !_interaction.InRangeUnobstructed(args.User, ent.Owner))
            return;

        if (_modelPractice != null)
        {
            args.Handled = true;
            if (_decision == null && ent.Owner == _assistant && CanRequest(ent.Owner, drill, out _breakerOn))
            {
                _expires = _timing.CurTime + LocalHandoff.Timeout;
                _decision = _modelPractice.Decide(_breakerOn);
                _modelPractice.NotifyTrainee("praystation-joint-pending");
            }
            return;
        }

        if (!_hands.TryDrop(ent.Owner, drill.Bulb))
            return;

        drill.Released = true;
        args.Handled = true;
        Say(ent, "praystation-power-drill-assistant-handoff");
    }

    private bool CanRequest(EntityUid npc, PowerDrillAssistantComponent drill, out bool breakerOn)
    {
        breakerOn = false;
        if (_modelPractice?.JointActive() != true || !Exists(drill.Engineer) ||
            !TryComp(_breaker, out ApcComponent? apc) ||
            !TryComp(_fixture, out PoweredLightComponent? light) || light.CurrentLit ||
            _lights.GetBulb(_fixture.Value) != null || !_hands.IsHolding(npc, drill.Bulb) ||
            !_interaction.InRangeUnobstructed(drill.Engineer, npc))
            return false;

        breakerOn = apc.MainBreakerEnabled;
        return true;
    }

    private void CheckOffer(EntityUid npc, PowerDrillAssistantComponent drill)
    {
        if (_decision is not { } decision)
            return;

        var expired = _timing.CurTime >= _expires;
        var speech = _speechCandidate;
        var valid = !expired && (speech == null || Nearby(drill.Engineer, npc)) &&
                    (speech == HandoffResult.Locate ? StillOnFloor(npc, drill) :
                        speech != HandoffResult.Failed && CanRequest(npc, drill, out var on) && on == _breakerOn);
        if (valid && !decision.IsCompleted)
            return;

        ClearDecision();
        // Only read a successfully completed task. The simulation thread never waits on inference.
#pragma warning disable RA0004
        var result = valid && decision.IsCompletedSuccessfully ? decision.Result : HandoffResult.Failed;
#pragma warning restore RA0004
        if (speech != null && result != speech && result != HandoffResult.Hold)
            result = HandoffResult.Failed;
        if (result == HandoffResult.Locate && speech == HandoffResult.Locate)
            Say(npc, "praystation-interview-location");
        else if (result == HandoffResult.Offer &&
            _hands.TryDrop(npc, drill.Bulb, Transform(npc).Coordinates.Offset(new System.Numerics.Vector2(-1, 0))))
        {
            drill.Released = true;
            if (_modelPractice?.IsInterview == true)
            {
                _dropSite = Transform(drill.Bulb).Coordinates;
                _conversationUntil = _timing.CurTime + TimeSpan.FromSeconds(25);
            }
            Say(npc, "praystation-joint-offered");
        }
        else if (result == HandoffResult.Hold)
            Say(npc, speech != null ? "praystation-interview-clarify" : "praystation-joint-held");
        else
            _modelPractice?.NotifyTrainee(expired || result == HandoffResult.Expired
                ? "praystation-joint-expired"
                : "praystation-joint-failed");
    }

    public override void Update(float frameTime)
    {
        if (_fixture is not { } fixture || _breaker is not { } breaker || _completed)
            return;

        if (_decision != null && _assistant is { } npc && TryComp(npc, out PowerDrillAssistantComponent? pending))
            CheckOffer(npc, pending);

        // The scripted timeout is never armed for joint practice.
        if (_assistant is { } assistant
            && TryComp(assistant, out PowerDrillAssistantComponent? drill)
            && !drill.Released
            && drill.DropAt is { } dropAt
            && _timing.CurTime >= dropAt)
        {
            if (_hands.IsHolding(assistant, drill.Bulb))
                _hands.TryDrop(assistant, drill.Bulb);

            if (!_hands.IsHolding(assistant, drill.Bulb))
            {
                drill.Released = true;
                Say(assistant, "praystation-power-drill-assistant-fallback");
            }
        }

        if (!TryComp(breaker, out ApcComponent? apc)
            || !apc.MainBreakerEnabled
            || !TryComp(fixture, out PoweredLightComponent? light)
            || !light.CurrentLit
            || !TryComp(fixture, out ApcPowerReceiverComponent? receiver)
            || receiver.Provider?.Net is not ApcNet { Apcs: [var servingApc] }
            || servingApc.Owner != breaker)
            return;

        _completed = true;
        if (_modelPractice?.IsInterview != true && _assistant is { } speaker && Exists(speaker))
            Say(speaker, "praystation-power-drill-assistant-restored");
    }

    private void OnRoundEnd(ref RoundEndTextAppendEvent args)
    {
        if (_fixture != null)
            args.AddLine(Loc.GetString(_completed
                ? "praystation-power-drill-round-complete"
                : "praystation-power-drill-round-incomplete"));
    }

    internal void EndPractice(EngineerPracticeSystem owner, EntityUid fixture)
    {
        if (_modelPractice == owner && _fixture == fixture)
            Reset();
    }

    private void OnRestart(RoundRestartCleanupEvent args) => Reset();

    private void Reset()
    {
        ClearDecision();
        _dropSite = null;
        _conversationUntil = TimeSpan.Zero;
        _modelPractice = null;
        _assistant = null;
        _breaker = null;
        _fixture = null;
        _completed = false;
    }

    private void Say(EntityUid speaker, string message) =>
        _chat.TrySendInGameICMessage(speaker, Loc.GetString(message), InGameICChatType.Speak, ChatTransmitRange.Normal);
}
