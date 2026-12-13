using Content.Server.Chat.Managers;
using Content.Server.Power.EntitySystems;
using Content.Shared.GameTicking;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.Praystation;

/// <summary>A no-console practice room for a single player on a dedicated local preview.</summary>
public sealed partial class EngineerPracticeSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private BlackoutBoardSystem _boards = default!;
    [Dependency] private ApcSystem _apc = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    internal Func<bool, System.Threading.Tasks.Task<HandoffResult>> Decide = LocalHandoff.Decide;
    private BlackoutBoardSystem.Board? _board;
    private EntityUid _trainee;
    private ICommonSession? _session;
    private string? _fault;
    private TimeSpan _deadline;
    private bool _faultStaged;
    private bool _started;
    private bool _completed;
    private EntityCoordinates _entry;

    public override void Initialize()
    {
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRestart);
    }

    private bool PrivateConfig() =>
        _config.GetCVar(PowerDrillCVars.Enabled)
        && _config.GetCVar(CVars.NetBindTo) == "127.0.0.1"
        && !_config.GetCVar(CVars.NetUPnP)
        && !_config.GetCVar(CVars.HubAdvertise)
        && (!_config.GetCVar(CVars.StatusEnabled)
            || _config.GetCVar(CVars.StatusBind) == $"127.0.0.1:{_config.GetCVar(CVars.NetPort)}");

    private void OnSpawn(PlayerSpawnCompleteEvent ev)
    {
        var fault = _config.GetCVar(PowerDrillCVars.EngineerPractice);
        if (fault is not ("breaker" or "switch" or "joint") || _board != null || !PrivateConfig())
            return;

        if (ev.JobId is not ("StationEngineer" or "ChiefEngineer"))
        {
            _chat.DispatchServerMessage(ev.Player, Loc.GetString("praystation-practice-engineer-only"));
            return;
        }

        _board = _boards.Create(includeVisitor: false);
        _trainee = ev.Mob;
        _session = ev.Player;
        _fault = fault;
        _deadline = _timing.CurTime + TimeSpan.FromSeconds(15);
    }

    public override void Update(float frameTime)
    {
        if (_board is not { } board || _session is not { } player)
            return;

        if (player.AttachedEntity != _trainee || !EntityManager.EntityExists(_trainee))
        {
            Cleanup();
            return;
        }

        if (!_faultStaged)
        {
            if (!_boards.IsLit(board))
            {
                if (_timing.CurTime >= _deadline)
                {
                    _chat.DispatchServerMessage(player, Loc.GetString("praystation-practice-unavailable"));
                    Cleanup();
                }
                return;
            }

            // Both wall-mounted controls face south. Put the trainee on the visible side.
            _entry = new EntityCoordinates(board.Grid, 1f, 0f);
            EntityManager.DeleteEntity(board.Engineer);
            if (_fault == "joint")
            {
                var origin = Transform(_trainee).Coordinates;
                _transform.SetCoordinates(_trainee, _entry);
                var drill = EntityManager.System<PowerDrillSystem>();
                if (!JointActive() || !drill.TryStart(_trainee, board.Fixture, out var assistant, out _,
                        automaticHandoff: false, modelPractice: this))
                {
                    _chat.DispatchServerMessage(player, Loc.GetString("praystation-practice-unavailable"));
                    _transform.SetCoordinates(_trainee, origin);
                    Cleanup();
                    return;
                }
                _transform.SetCoordinates(assistant, new(board.Grid, 2f, -0.5f));
            }
            else if (_fault == "switch")
            {
                var fault = _boards.Start(board, BlackoutBoardSystem.Switch);
                // Keep the switch clickable on its own tile, with no overlapping fixture.
                if (fault.LightSwitch is { } lightSwitch)
                    _transform.SetCoordinates(lightSwitch, new(board.Grid, 1.5f, 1.5f));
            }
            else
                _apc.ApcToggleBreaker(board.Breaker);

            _faultStaged = true;
            _deadline = _timing.CurTime + TimeSpan.FromSeconds(5);
            return;
        }

        if (!_started)
        {
            if (_boards.IsLit(board))
            {
                if (_timing.CurTime >= _deadline)
                {
                    _chat.DispatchServerMessage(player, Loc.GetString("praystation-practice-unavailable"));
                    Cleanup();
                }
                return;
            }

            _transform.SetCoordinates(_trainee, _entry);
            _chat.DispatchServerMessage(player, Loc.GetString("praystation-practice-objective"));
            _started = true;
            return;
        }

        if (_completed || !_boards.IsLit(board))
            return;

        _chat.DispatchServerMessage(player, Loc.GetString("praystation-practice-restored"));
        _completed = true;
    }

    internal bool JointActive() =>
        _fault == "joint" && !_completed && _session?.Status == SessionStatus.InGame && _session.AttachedEntity == _trainee &&
        _config.GetCVar(PowerDrillCVars.EngineerPractice) == "joint" && PrivateConfig();

    internal void NotifyTrainee(string message)
    {
        if (_session is { } player && JointActive())
            _chat.DispatchServerMessage(player, Loc.GetString(message), suppressLog: true);
    }

    private void Cleanup()
    {
        if (_board is { } board)
        {
            if (_fault == "joint")
                EntityManager.System<PowerDrillSystem>().EndPractice(this, board.Fixture);
            QueueDel(board.Map);
        }
        Reset();
    }

    private void OnRestart(RoundRestartCleanupEvent _) => Reset();

    private void Reset()
    {
        Decide = LocalHandoff.Decide;
        _board = null;
        _session = null;
        _faultStaged = _started = _completed = false;
    }
}
