using System.Linq;

using Stopwatch = System.Diagnostics.Stopwatch;
using System.IO;
using System.Text.Json;
using Content.Server.GameTicking;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Components;
using Robust.Shared.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace Content.Server.Praystation;

/// <summary>A bounded, file-only policy bridge for an explicitly opted-in loopback server.</summary>
public sealed partial class LiveBlackoutSystem : EntitySystem
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250);
    private const int MaxActionBytes = 256;

    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ServerGameTicker _ticker = default!;
    [Dependency] private BlackoutBoardSystem _boards = default!;
    [Dependency] private BlackoutNavigationSystem _navigation = default!;
    [Dependency] private BlackoutPhysicalStepSystem _physicsSteps = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private string? _mailbox;
    private BlackoutNavigationLayout? _layout;
    private string? _layoutName;
    private bool _usePhysics;
    private bool _physicsPending;
    private string _scenario = BlackoutBoardSystem.Basic;
    private int _budget = 24;
    private BlackoutBoardSystem.Board? _board;
    private BlackoutBoardSystem.Fault? _fault;
    private Decision? _pending;
    private TimeSpan _nextUpdate;
    private readonly Stopwatch _wait = new();
    private int _steps;
    private int _rejected;
    private bool _asked;
    private bool _waitingForAction;
    private bool _finished;
    private Rejection? _lastRejection;
    private string? _witnessData;
    private bool _witnessPlaced;
    private bool _witnessSawBlackout;
    private bool? _finalLight;
    private const string WitnessUser = "BlackoutWitness";

    private sealed record Rejection(string Action, string Reason);
    private sealed record Decision(object Before, object SceneObjects, string Action,
        string? Rejection);

    public override void Initialize()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRestart);
        if (Environment.GetEnvironmentVariable("PRAYSTATION_LIVE_LAB_MAILBOX") is not { } path)
            return;
        var scenario = Environment.GetEnvironmentVariable("PRAYSTATION_LIVE_LAB_SCENARIO") ?? BlackoutBoardSystem.Basic;
        var budget = Environment.GetEnvironmentVariable("PRAYSTATION_LIVE_LAB_BUDGET") ?? "24";
        var maxBudget = BlackoutNavigationSystem.IsSearch(scenario) ? 72 : 24;
        if (!Path.IsPathFullyQualified(path)
            || (scenario is not (BlackoutBoardSystem.Basic or BlackoutBoardSystem.Switch
                or BlackoutBoardSystem.BrokenBulb or BlackoutBoardSystem.Compound)
                && !BlackoutNavigationSystem.IsSearch(scenario))
            || !int.TryParse(budget, out _budget) || _budget < 8 || _budget > maxBudget)
        {
            Log.Error($"Live Blackout Lab requires an absolute mailbox path, a known fault, and an 8–{maxBudget} decision budget.");
            return;
        }
        // The launcher owns this fresh directory; never consume a previous run's files.
        if (!Directory.Exists(path) || Directory.EnumerateFileSystemEntries(path).Any())
        {
            Log.Error("Live Blackout Lab requires a fresh, empty mailbox.");
            return;
        }
        _mailbox = path;
        _scenario = scenario;
        _usePhysics = Environment.GetEnvironmentVariable("PRAYSTATION_LIVE_LAB_PHYSICAL_MOVES") == "1";
        if (_usePhysics && !BlackoutNavigationSystem.IsSearch(scenario))
        {
            Fail("Physical steps require a search scenario.");
            return;
        }
        if (BlackoutNavigationSystem.IsSearch(scenario))
        {
            var name = Environment.GetEnvironmentVariable("PRAYSTATION_LIVE_LAB_LAYOUT") ?? "corner";
            if (!BlackoutNavigationLayout.IsSupported(name))
            {
                Fail("Unknown navigation layout.");
                return;
            }
            _layoutName = name;
            _layout = BlackoutNavigationLayout.Create(name);
        }
        _witnessData = Environment.GetEnvironmentVariable("PRAYSTATION_LIVE_LAB_WITNESS_DATA");
        if (_witnessData != null && (!Path.IsPathFullyQualified(_witnessData) || !Directory.Exists(_witnessData)))
            Fail("The live witness requires a disposable client data directory.");
    }

    private bool PrivateConfig() =>
        _config.GetCVar(PowerDrillCVars.Enabled)
        && _config.GetCVar(CVars.NetBindTo) == "127.0.0.1"
        && !_config.GetCVar(CVars.NetUPnP)
        && !_config.GetCVar(CVars.HubAdvertise)
        && (!_config.GetCVar(CVars.StatusEnabled)
            || _config.GetCVar(CVars.StatusBind) == $"127.0.0.1:{_config.GetCVar(CVars.NetPort)}");

    public override void Update(float frameTime)
    {
        if (_mailbox is null || _finished || _timing.CurTime < _nextUpdate)
            return;
        if (!PrivateConfig())
        {
            Fail("The live lab requires explicit drill opt-in and loopback-only game and status listeners.");
            return;
        }
        if (_ticker.RunLevel != GameRunLevel.InRound)
            return;

        _nextUpdate = _timing.CurTime + PollInterval;
        try
        {
            TickBoard();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            Log.Error($"Live Blackout Lab stopped ({ex.GetType().Name}).");
            Fail("The lab could not advance its game board or mailbox.");
        }
    }

    private void TickBoard()
    {
        if (_board is null)
        {
            _board = _boards.Create(includeVisitor: false, layout: _layout);
            _wait.Restart();
            return;
        }
        if (_finalLight is { } finalLight)
        {
            if (_witnessData is null || WitnessSaw(finalLight))
                Finish(finalLight);
            return;
        }
        if (_fault is null)
        {
            if (!_boards.IsLit(_board))
            {
                if (_wait.Elapsed > TimeSpan.FromSeconds(10) && !_witnessPlaced)
                    Fail("The board never reached a powered, lit baseline.");
                return;
            }

            if (_witnessData != null)
            {
                if (!PlaceWitness(_board) || !WitnessSaw(true))
                    return;
            }

            var fault = _scenario switch
            {
                BlackoutNavigationSystem.HandoffScenario => BlackoutBoardSystem.Basic,
                BlackoutNavigationSystem.Scenario => BlackoutBoardSystem.Switch,
                BlackoutNavigationSystem.CompoundScenario => BlackoutBoardSystem.Compound,
                _ => _scenario,
            };
            _fault = _boards.Start(_board, fault, _layout);
            if (_boards.Observe(_fault).LightOn)
            {
                Fail("The fault did not extinguish the working light.");
                return;
            }
            Log.Info($"Live Blackout Lab started {_scenario} in the standalone server.");
            _wait.Restart();
        }

        if (_witnessData != null && !_witnessSawBlackout)
        {
            if (!WitnessSaw(false))
                return;
            _witnessSawBlackout = true;
        }

        if (_pending is { } decision)
        {
            if (_physicsPending)
            {
                if (!_physicsSteps.TryConsume(out var failure))
                {
                    if (_wait.Elapsed > TimeSpan.FromSeconds(15))
                        Fail("The physical step failed to finish.");
                    return;
                }
                _physicsPending = false;
                if (failure != null)
                {
                    _rejected++;
                    _lastRejection = new(decision.Action, failure);
                    decision = decision with { Rejection = failure };
                }
            }

            var after = _boards.Observe(_fault);
            Write($"step-{_steps}.json", new
            {
                step = _steps, decision.Before, decision.SceneObjects, decision.Action,
                accepted = decision.Rejection == null, decision.Rejection,
                after = _layout == null ? (object) after : _navigation.Observe(_fault, _layout, after),
            });
            _pending = null;
            _steps++;
            if (after.LightOn || _steps == _budget)
            {
                _finalLight = after.LightOn;
                _wait.Restart();
                return;
            }
        }

        var actual = _boards.Observe(_fault);
        var before = _layout == null ? (object) actual : _navigation.Observe(_fault, _layout, actual);
        var sceneObjects = _layout == null ? _boards.Describe(_fault, actual) : _navigation.Describe(_fault, _layout, actual);
        var catalog = _layout == null ? _fault.Catalog : _navigation.Catalog(_fault);
        if (!_waitingForAction)
        {
            Write($"request-{_steps}.json", new
            {
                step = _steps, observation = before, sceneObjects,
                actions = catalog, lastRejection = _lastRejection,
            });
            _waitingForAction = true;
            _wait.Restart();
            return;
        }

        var response = Path.Combine(_mailbox!, $"action-{_steps}.json");
        if (!File.Exists(response))
        {
            if (_wait.Elapsed > TimeSpan.FromSeconds(120))
                Fail("The policy did not send a decision within 120 seconds.");
            return;
        }
        using var stream = File.OpenRead(response);
        if (stream.Length > MaxActionBytes)
        {
            Fail("The policy decision exceeded the action size limit.");
            return;
        }
        var action = JsonSerializer.Deserialize<string>(stream);
        if (action is null || !catalog.Contains(action))
            action = "invalid";
        var rejection = _layout == null
            ? _boards.Apply(_fault, action, actual)
            : _navigation.Apply(_fault, _layout, action, actual, _usePhysics, out _physicsPending);
        if (_physicsPending)
            _wait.Restart();
        if (rejection != null)
            _rejected++;
        _lastRejection = rejection == null ? null : new(action, rejection);
        if (action == "ask_assistant" && rejection == null)
            _asked = true;
        _pending = new(before, sceneObjects, action, rejection);
        _waitingForAction = false;
        _nextUpdate = _timing.CurTime + Settle;
    }

    private bool PlaceWitness(BlackoutBoardSystem.Board board)
    {
        if (_witnessPlaced)
            return true;
        if (_wait.Elapsed > TimeSpan.FromSeconds(120))
        {
            Fail("The local witness client did not reach the round.");
            return false;
        }
        if (!_players.TryGetSessionByUsername(WitnessUser, out var session) || session.AttachedEntity is null)
            return false;

        // This is a separate, disposable loopback server and a reserved observer login,
        // never a player on the station or in the caller's existing game.
        _ticker.JoinAsObserver(session);
        if (session.AttachedEntity is not { } ghost || !HasComp<GhostComponent>(ghost))
            throw new InvalidOperationException("The witness did not become a non-playing observer.");
        _transform.SetCoordinates(ghost, Transform(_layout == null ? board.Engineer : board.Fixture).Coordinates);
        var path = Path.Combine(_witnessData!, "praystation-witness-target.txt");
        File.WriteAllText(path + ".tmp", $"{_config.GetCVar(CVars.NetPort)}\n{GetNetEntity(board.Fixture)}\n");
        File.Move(path + ".tmp", path);
        _witnessPlaced = true;
        _wait.Restart();
        return true;
    }

    private bool WitnessSaw(bool expected)
    {
        bool? latest = null;
        for (var index = 0; index < 12; index++)
        {
            var path = Path.Combine(_witnessData!, $"praystation-witness-{index}.json");
            if (!File.Exists(path))
                break;
            using var stream = File.OpenRead(path);
            if (stream.Length > 16)
                break;
            latest = JsonSerializer.Deserialize<bool>(stream);
        }
        if (latest == expected)
            return true;
        if (_wait.Elapsed > TimeSpan.FromSeconds(120))
            Fail("The local witness did not observe the expected replicated light state.");
        return false;
    }

    private void Finish(bool restored)
    {
        var result = new Dictionary<string, object>
        {
            ["schema"] = 2, ["scenario"] = _scenario, ["backend"] = "standalone",
            ["restored"] = restored, ["handoffRequested"] = _asked, ["steps"] = _steps,
            ["rejectedActions"] = _rejected, ["decisionBudget"] = _budget,
        };
        if (_layoutName != null)
            result.Add("layout", _layoutName);
        if (_usePhysics)
            result.Add("motion", "physics");
        Write("result.json", result);
        Log.Info($"Live Blackout Lab finished: {_steps} decisions, restored={restored}.");
        _finished = true;
    }

    private void OnRestart(RoundRestartCleanupEvent args)
    {
        if (_board != null && !_finished)
            Fail("The round changed before the live lab finished.");
    }

    private void Fail(string reason)
    {
        _physicsSteps.Cancel();
        _physicsPending = false;
        _finished = true;
        Log.Error(reason);
        try
        {
            Write("error.json", new { reason });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("The live lab could not write its error report.");
        }
    }

    private void Write(string name, object value)
    {
        var path = Path.Combine(_mailbox!, name);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Json));
        File.Move(path + ".tmp", path);
    }
}
