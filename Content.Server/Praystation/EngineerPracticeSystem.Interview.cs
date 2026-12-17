using Content.Server.Atmos.EntitySystems;
using Content.Server.Chat.Systems;
using Content.Server.EUI;
using Content.Shared.Atmos.Components;
using Content.Shared.Chat;
using Content.Shared.Coordinates;
using Content.Shared.Eui;
using Content.Shared.Interaction;
using Content.Shared.Praystation;
using Robust.Shared;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.Praystation;

[RegisterComponent]
public sealed partial class InterviewClerkComponent : Component;

public sealed partial class EngineerPracticeSystem
{
    [Dependency] private ChatSystem _speech = default!;
    [Dependency] private EuiManager _eui = default!;

    private EntityUid? _clerk;
    private EntityUid? _applicant;
    private EntityCoordinates _stationEntry;
    private TimeSpan _questionAt;
    private InterviewCreditEui? _form;
    private bool _signed;

    internal bool InterviewEnabled => _config.GetCVar(PowerDrillCVars.EngineerPractice) == "interview"
        && _config.GetCVar(CVars.NetMaxConnections) == 1 && PrivateConfig();

    internal bool IsInterview => _fault == "interview";

    // Wait for a real lit fixture and give the client time to receive the room before anyone speaks.
    private bool ReadyForAssessment(BlackoutBoardSystem.Board board)
    {
        if (_clerk == null)
        {
            _stationEntry = Transform(_trainee).Coordinates;
            Del(board.Engineer);
            FurnishOffice(board.Grid);
            _transform.SetCoordinates(_trainee, _entry);
            _questionAt = _timing.CurTime + TimeSpan.FromSeconds(1);
            _deadline = _questionAt + TimeSpan.FromSeconds(5);
            return false;
        }

        if (_timing.CurTime < _questionAt)
            return false;
        if (_questionAt != TimeSpan.Zero)
        {
            ClerkSays("praystation-interview-question");
            _questionAt = TimeSpan.Zero;
        }
        return _timing.CurTime >= _deadline;
    }

    private void FurnishOffice(EntityUid grid)
    {
        // Leave enough reflected light to see silhouettes during the outage.
        EntityManager.System<SharedMapSystem>().SetAmbientLight(Transform(grid).MapID, Color.FromHex("#545E72"));
        for (var x = -2; x <= 3; x++)
        for (var y = -2; y <= 2; y++)
        {
            if (x is -2 or 3 || y is -2 or 2)
                SpawnAttachedTo(x == -2 && y == 1 ? "WallSolidRust" : "WallSolid", grid.ToCoordinates(x + 0.5f, y + 0.5f));
        }

        // Walls seal the steel tiles off from map air. Fill them once, before anyone enters.
        EntityManager.System<AtmosphereSystem>().RebuildGridAtmosphere(
            (grid, EnsureComp<GridAtmosphereComponent>(grid), Comp<MapGridComponent>(grid)));

        SpawnAttachedTo("TableWood", grid.ToCoordinates(-0.5f, 0.5f));
        SpawnAttachedTo("Paper", grid.ToCoordinates(-0.35f, 0.42f));
        SpawnAttachedTo("DrinkMug", grid.ToCoordinates(-0.76f, 0.7f));
        SpawnAttachedTo("ChairOfficeDark", grid.ToCoordinates(-0.5f, -0.5f));
        SpawnAttachedTo("FilingCabinet", grid.ToCoordinates(2.5f, 1.5f));
        SpawnAttachedTo("PottedPlant2", grid.ToCoordinates(0.5f, 1.5f));
        _clerk = SpawnAttachedTo("PraystationRecruiter", grid.ToCoordinates(-0.5f, 1.5f));
        AddComp<InterviewClerkComponent>(_clerk.Value);
        _applicant = SpawnAttachedTo("PraystationApplicant", grid.ToCoordinates(1.8f, -0.4f));
    }

    private void ClerkSays(string key)
    {
        if (_clerk is { } clerk && Exists(clerk))
            _speech.TrySendInGameICMessage(clerk, Loc.GetString(key), InGameICChatType.Speak, ChatTransmitRange.Normal);
    }

    private void OnClerk(Entity<InterviewClerkComponent> clerk, ref InteractHandEvent args)
    {
        if (clerk.Owner != _clerk || args.User != _trainee || !_completed || _signed)
            return;
        args.Handled = true;
        OpenCredit();
    }

    private void UpdateGuide()
    {
        if (_signed)
            return;

        var (step, target) = _completed
            ? (_form is { IsShutDown: false } ? InterviewStep.Credit : InterviewStep.Reopen, _clerk)
            : EntityManager.System<PowerDrillSystem>().InterviewProgress(_trainee);
        var guide = EnsureComp<InterviewGuideComponent>(_trainee);
        if (guide.Step == step && guide.Target == target)
            return;

        guide.Step = step;
        guide.Target = target;
        Dirty(_trainee, guide);
    }

    private void OpenCredit()
    {
        if (_session is not { } player || _form is { IsShutDown: false })
            return;
        _form = new InterviewCreditEui(RecordCredit, () =>
            _chat.DispatchServerMessage(player, Loc.GetString("praystation-interview-reopen"), suppressLog: true));
        _eui.OpenEui(_form, player);
    }

    private void RecordCredit(InterviewCreditEui form, bool share)
    {
        if (_form != form || _signed || !_completed || _session?.AttachedEntity != _trainee ||
            !IsInterview || !InterviewEnabled)
            return;

        _signed = true;
        RemComp<InterviewGuideComponent>(_trainee);
        ClerkSays(share ? "praystation-interview-shared" : "praystation-interview-solo");
        _chat.DispatchServerMessage(_session, Loc.GetString("praystation-interview-end"));
    }

    private void ResetInterview()
    {
        if (_form is { IsShutDown: false })
            _form.Close();
        if (IsInterview && Exists(_trainee))
            RemComp<InterviewGuideComponent>(_trainee);
        _form = null;
        _clerk = _applicant = null;
        _signed = false;
    }
}

public sealed partial class InterviewCreditEui(Action<InterviewCreditEui, bool> record, Action dismissed) : BaseEui
{
    public override void HandleMessage(EuiMessageBase msg)
    {
        if (msg is InterviewCreditMessage answer)
        {
            record(this, answer.Share);
            Close();
            return;
        }
        if (msg is CloseEuiMessage)
            dismissed();
        base.HandleMessage(msg);
    }
}
