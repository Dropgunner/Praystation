#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client.Praystation.UI;
using Content.Client.Power.APC.UI;
using Content.Server.Praystation;
using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Robust.Shared;
using Content.Client.LateJoin;
using Content.Client.Lobby.UI;
using Content.Client.UserInterface.Systems.Inventory.Widgets;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.IntegrationTests.Pair;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Server.Roles;
using Content.Server.Station.Systems;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Inventory;
using Content.Shared.Storage;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Content.Shared.Maps;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Station.Components;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests.Round;

[TestFixture]
public sealed class JobTest : GameTest
{
    private static readonly ProtoId<JobPrototype> Passenger = "Passenger";
    private static readonly ProtoId<JobPrototype> Engineer = "StationEngineer";
    private static readonly ProtoId<JobPrototype> Captain = "Captain";

    private static string _map = "JobTestMap";
    private const string JobWeightOverrideMap = "JobWeightOverrideTestMap";
    private const string JobWeightOverride = "JobWeightOverride";

    [TestPrototypes]
    private static readonly string JobTestMap = @$"
- type: gameMap
  id: {_map}
  mapName: {_map}
  mapPath: /Maps/Test/empty.yml
  minPlayers: 0
  stations:
    Empty:
      stationProto: StandardNanotrasenStation
      components:
        - type: StationNameSetup
          mapNameTemplate: ""Empty""
        - type: StationJobs
          availableJobs:
            {Passenger}: [ -1, -1 ]
            {Engineer}: [ -1, -1 ]
            {Captain}: [ 1, 1 ]

- type: gameMap
  id: {JobWeightOverrideMap}
  mapName: {JobWeightOverrideMap}
  mapPath: /Maps/Test/empty.yml
  minPlayers: 0
  jobWeights: {JobWeightOverride}
  stations:
    Empty:
      stationProto: StandardNanotrasenStation
      components:
        - type: StationNameSetup
          mapNameTemplate: ""Empty""
        - type: StationJobs
          availableJobs:
            {Passenger}: [ 1, 1 ]
            {Engineer}: [ 1, 1 ]
            {Captain}: [ 1, 1 ]

- type: jobWeight
  id: {JobWeightOverride}
  weights:
    {Passenger}: 30
";

    public override PoolSettings PoolSettings => new()
    {
        DummyTicker = false,
        Connected = true,
        InLobby = true
    };

    private void AssertJob(TestPair pair, ProtoId<JobPrototype> job, NetUserId? user = null, bool isAntag = false)
    {
        var jobSys = pair.Server.System<SharedJobSystem>();
        var mindSys = pair.Server.System<MindSystem>();
        var roleSys = pair.Server.System<RoleSystem>();
        var ticker = pair.Server.System<ServerGameTicker>();

        user ??= pair.Client.User!.Value;

        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        Assert.That(ticker.PlayerGameStatuses[user.Value], Is.EqualTo(PlayerGameStatus.JoinedGame));

        var uid = pair.Server.PlayerMan.SessionsDict.GetValueOrDefault(user.Value)?.AttachedEntity;
        Assert.That(pair.Server.EntMan.EntityExists(uid));
        var mind = mindSys.GetMind(uid!.Value);
        Assert.That(pair.Server.EntMan.EntityExists(mind));
        Assert.That(jobSys.MindTryGetJobId(mind, out var actualJob));
        Assert.That(actualJob, Is.EqualTo(job));
        Assert.That(roleSys.MindIsAntagonist(mind), Is.EqualTo(isAntag));
    }

    /// <summary>
    /// Simple test that checks that starting the round spawns the player into the test map as a passenger.
    /// </summary>
    [Test]
    public async Task StartRoundTest()
    {
        var pair = Pair;

        pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        var ticker = pair.Server.System<ServerGameTicker>();

        // Initially in the lobby
        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PreRoundLobby));
        Assert.That(pair.Client.AttachedEntity, Is.Null);
        Assert.That(ticker.PlayerGameStatuses[pair.Client.User!.Value], Is.EqualTo(PlayerGameStatus.NotReadyToPlay));

        // Ready up and start the round
        ticker.ToggleReadyAll(true);
        Assert.That(ticker.PlayerGameStatuses[pair.Client.User!.Value], Is.EqualTo(PlayerGameStatus.ReadyToPlay));
        await pair.Server.WaitPost(() => ticker.StartRound());
        await pair.RunTicksSync(10);

        AssertJob(pair, Passenger);

        await pair.Server.WaitPost(() => ticker.RestartRound());
    }

    [TestCase("Passenger", "back")]
    [TestCase("StationEngineer", "belt")]
    public async Task FirstShiftShowsActualJobAndOpensEquippedStorage(string jobId, string slot)
    {
        var pair = Pair;
        var job = new ProtoId<JobPrototype>(jobId);
        pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        var ticker = pair.Server.System<ServerGameTicker>();
        await pair.SetJobPriorities((job, JobPriority.High));
        ticker.ToggleReadyAll(true);
        await pair.Server.WaitPost(() => ticker.StartRound());
        await pair.RunTicksSync(15);
        AssertJob(pair, job);

        EntityUid storage = default;
        await Server.WaitAssertion(() =>
        {
            var body = ServerSession!.AttachedEntity!.Value;
            var inventory = Server.System<InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(body, slot, out var item), Is.True);
            Assert.That(SEntMan.HasComponent<StorageComponent>(item), Is.True);
            storage = item!.Value;
        });

        Button shortcut = null!;
        FirstRoundControls firstShift = null!;
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var gear = ui.GetActiveUIWidgetOrNull<InventoryGui>();
            Assert.That(gear, Is.Not.Null);
            shortcut = slot == "back" ? gear!.BackpackButton : gear!.BeltButton;
            Assert.That(shortcut.Visible, Is.True);
            Assert.That(gear.InventoryButton.Visible, Is.True);
            firstShift = FindFirstShift(ui.ActiveScreen!)!;
            Assert.That(firstShift, Is.Not.Null);
        });

        await ClickHudButton(firstShift.Children.OfType<Button>().Single());
        await pair.RunTicksSync(15);
        await Client.WaitAssertion(() =>
            Assert.That(firstShift.CurrentTaskText, Is.EqualTo(Loc.GetString(FirstRoundControls.TaskKey(job)))));

        await ClickHudButton(shortcut);
        await pair.RunTicksSync(20);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<SharedUserInterfaceSystem>().IsUiOpen(storage, StorageComponent.StorageUiKey.Key),
                Is.True, "The HUD shortcut should open the actual equipped storage.");
        });
        await pair.Server.WaitPost(() => ticker.RestartRound());
    }

    [Test]
    public async Task LateJoinSearchAndConfirmationFollowLiveSlotAvailability()
    {
        Pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        var ticker = Server.System<ServerGameTicker>();
        var stationJobs = Server.System<ServerStationJobsSystem>();
        var station = default(EntityUid);

        await Server.WaitPost(() => ticker.StartRound(force: true));
        await Pair.RunTicksSync(16);
        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        Assert.That(Client.AttachedEntity, Is.Null);
        await Server.WaitAssertion(() =>
        {
            station = Server.System<ServerStationSystem>().GetStations().Single().Owner;
            Assert.That(stationJobs.TrySetJobSlot(station, Engineer.Id, 0), Is.True);
        });
        await Pair.RunTicksSync(10);

        Button choose = null!;
        await Client.WaitAssertion(() =>
        {
            var lobby = Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen as LobbyGui;
            Assert.That(lobby, Is.Not.Null);
            choose = lobby!.ReadyButton;
            Assert.That(choose.Text, Is.EqualTo(Loc.GetString("praystation-lobby-choose-job")));
        });
        await ClickHudButton(choose);
        await ClickHudButton(choose); // Rapid repeated open requests should not accumulate windows.

        LateJoinGui picker = null!;
        LineEdit search = null!;
        Button confirm = null!;
        await Client.WaitAssertion(() =>
        {
            var root = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
            picker = root.Children.OfType<LateJoinGui>().Single();
            search = Descendants(picker).OfType<LineEdit>().Single();
            confirm = Descendants(picker).OfType<Button>().Single(button =>
                button.Text == Loc.GetString("praystation-jobs-select"));
            Assert.That(confirm.Disabled, Is.True);

            search.SetText("zzzz-nothing-matches", invokeEvent: true);
            Assert.That(Descendants(picker).OfType<JobButton>().Any(button => button.Visible), Is.False);
            Assert.That(Descendants(picker).OfType<Label>().Any(label =>
                label.Visible && label.Text == Loc.GetString("praystation-jobs-no-match")), Is.True);

            search.SetText("station eng", invokeEvent: true);
            var full = Descendants(picker).OfType<JobButton>().Single(button => button.JobId == Engineer.Id);
            Assert.That(full.Visible, Is.True);
            Assert.That(full.Disabled, Is.True);
            Assert.That(confirm.Disabled, Is.True);
        });

        await Server.WaitAssertion(() => Assert.That(stationJobs.TrySetJobSlot(station, Engineer.Id, 1), Is.True));
        await Pair.RunTicksSync(10);

        JobButton chosen = null!;
        await Client.WaitAssertion(() =>
        {
            chosen = Descendants(picker).OfType<JobButton>().Single(button => button.JobId == Engineer.Id);
            Assert.That(chosen.Visible, Is.True, "Keep the filter when job slots are refreshed.");
            Assert.That(chosen.Disabled, Is.False);
        });
        await ClickHudButton(chosen);
        Assert.That(Client.AttachedEntity, Is.Null, "Selecting a job must not immediately spawn.");
        await Client.WaitAssertion(() =>
        {
            Assert.That(confirm.Disabled, Is.False);
            Assert.That(confirm.Text, Is.EqualTo(Loc.GetString("praystation-jobs-join", ("job", chosen.JobLocalisedName))));
        });
        await ClickHudButton(confirm);
        await Pair.RunTicksSync(20);
        AssertJob(Pair, Engineer);

        await Server.WaitPost(() => ticker.RestartRound());

        static IEnumerable<Control> Descendants(Control root)
        {
            foreach (var child in root.Children)
            {
                yield return child;
                foreach (var subchild in Descendants(child))
                    yield return subchild;
            }
        }
    }

    [TestCase("breaker")]
    [TestCase("switch")]
    public async Task PrivateEngineerPracticeStartsDarkAndWorksWithNormalControls(string fault)
    {
        Pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        await OverrideCVar(Side.Server, CVars.NetBindTo, "127.0.0.1", sync: false);
        await OverrideCVar(Side.Server, CVars.NetUPnP, false, sync: false);
        await OverrideCVar(Side.Server, CVars.HubAdvertise, false, sync: false);
        await OverrideCVar(Side.Server, CVars.StatusEnabled, false, sync: false);
        await OverrideCVar(Side.Server, PowerDrillCVars.Enabled, true, sync: false);
        await OverrideCVar(Side.Server, PowerDrillCVars.EngineerPractice, fault, sync: false);

        var ticker = Server.System<ServerGameTicker>();
        await Server.WaitPost(() => ticker.StartRound(force: true));
        await Pair.RunTicksSync(16);
        Button choose = null!;
        await Client.WaitAssertion(() =>
        {
            choose = ((LobbyGui) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!).ReadyButton;
        });
        await ClickHudButton(choose);
        LateJoinGui picker = null!;
        JobButton chosen = null!;
        Button confirm = null!;
        await Client.WaitAssertion(() =>
        {
            picker = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<LateJoinGui>().Single();
            chosen = TestDescendants(picker).OfType<JobButton>().Single(button => button.JobId == Engineer.Id);
            confirm = TestDescendants(picker).OfType<Button>().Single(button => button.Text == Loc.GetString("praystation-jobs-select"));
        });
        await ClickHudButton(chosen);
        await ClickHudButton(confirm);
        await Pair.RunTicksSync(50);
        AssertJob(Pair, Engineer);

        EntityUid fixture = default;
        await Server.WaitAssertion(() =>
        {
            var player = Server.PlayerMan.SessionsDict[Client.User!.Value].AttachedEntity!.Value;
            var grid = SEntMan.GetComponent<TransformComponent>(player).GridUid;
            Assert.That(grid, Is.Not.Null);
            var contents = SEntMan.EntityQuery<MetaDataComponent, TransformComponent>(true)
                .Where(e => e.Item2.GridUid == grid).ToArray();
            fixture = contents.Single(e => e.Item1.EntityPrototype?.ID == "Poweredlight").Item1.Owner;
            Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.False);
            Assert.That(contents.Any(e => e.Item1.EntityPrototype?.ID == "PraystationPowerDrillAssistant"), Is.False);
            var powerPanel = contents.Single(e => e.Item1.EntityPrototype?.ID == "APCBasic").Item1.Owner;
            Server.System<SharedInteractionSystem>().InteractionActivate(player, powerPanel);
        });
        await Pair.RunTicksSync(10);

        Button breaker = null!;
        ApcMenu panel = null!;
        await Client.WaitAssertion(() =>
        {
            panel = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<ApcMenu>().Single();
            breaker = TestDescendants(panel).OfType<Button>().Single(button => button.Name == "BreakerButton");
            Assert.That(breaker.Disabled, Is.False);
            Assert.That(TestDescendants(panel).OfType<Label>().Single(label => label.Name == "BreakerState").Text, Is.EqualTo(Loc.GetString(
                fault == "breaker" ? "apc-menu-breaker-off" : "apc-menu-breaker-on")));
        });
        if (fault == "breaker")
            await ClickHudButton(breaker);
        else
        {
            await Client.WaitPost(() => panel.Close());
            await Server.WaitPost(() =>
            {
                var player = Server.PlayerMan.SessionsDict[Client.User!.Value].AttachedEntity!.Value;
                var grid = SEntMan.GetComponent<TransformComponent>(player).GridUid;
                var sw = SEntMan.EntityQuery<MetaDataComponent, TransformComponent>(true)
                    .Single(e => e.Item2.GridUid == grid && e.Item1.EntityPrototype?.ID == "SignalSwitch").Item1.Owner;
                Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.False,
                    "An on breaker does not mean the light is on.");
                var interaction = Server.System<SharedInteractionSystem>();
                interaction.UserInteraction(player, SEntMan.GetComponent<TransformComponent>(sw).Coordinates, sw, checkCanInteract: true);
            });
        }

        await Pair.RunTicksSync(20);
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.True));
        await Server.WaitPost(() => ticker.RestartRound());
    }

    private static IEnumerable<Control> TestDescendants(Control root)
    {
        foreach (var child in root.Children)
        {
            yield return child;
            foreach (var subchild in TestDescendants(child))
                yield return subchild;
        }
    }

    private static FirstRoundControls? FindFirstShift(Control control)
    {
        if (control is FirstRoundControls tip)
            return tip;
        foreach (var child in control.Children)
            if (FindFirstShift(child) is { } result)
                return result;
        return null;
    }

    private async Task ClickHudButton(BaseButton button)
    {
        var coords = new ScreenCoordinates(button.GlobalPixelPosition + button.PixelSize / 2,
            button.Window?.Id ?? default);
        var relative = coords.Position / button.UIScale - button.GlobalPosition;
        var relativePixels = coords.Position - button.GlobalPixelPosition;
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await Client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                state, coords, default, relative, relativePixels));
            await Pair.RunTicksSync(1);
        }
    }

    /// <summary>
    /// Check that job preferences are respected.
    /// </summary>
    [Test]
    public async Task JobPreferenceTest()
    {
        var pair = Pair;

        pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        var ticker = pair.Server.System<ServerGameTicker>();
        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PreRoundLobby));
        Assert.That(pair.Client.AttachedEntity, Is.Null);

        await pair.SetJobPriorities((Passenger, JobPriority.Never), (Engineer, JobPriority.High));
        ticker.ToggleReadyAll(true);
        await pair.Server.WaitPost(() => ticker.StartRound());
        await pair.RunTicksSync(10);

        AssertJob(pair, Engineer);

        await pair.Server.WaitPost(() => ticker.RestartRound());
        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PreRoundLobby));
        await pair.SetJobPriorities((Passenger, JobPriority.High), (Engineer, JobPriority.Never));
        ticker.ToggleReadyAll(true);
        await pair.Server.WaitPost(() => ticker.StartRound());
        await pair.RunTicksSync(10);

        AssertJob(pair, Passenger);

        await pair.Server.WaitPost(() => ticker.RestartRound());
    }

    /// <summary>
    /// Check high priority jobs (e.g., captain) are selected before other roles, even if it means a player does not
    /// get their preferred job.
    /// </summary>
    [Test]
    public async Task JobWeightTest()
    {
        var pair = Pair;

        pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        var ticker = pair.Server.System<ServerGameTicker>();
        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PreRoundLobby));
        Assert.That(pair.Client.AttachedEntity, Is.Null);

        var stationJobs = pair.Server.System<ServerStationJobsSystem>();
        var captain = pair.Server.ProtoMan.Index(Captain);
        var engineer = pair.Server.ProtoMan.Index(Engineer);
        var passenger = pair.Server.ProtoMan.Index(Passenger);
        Assert.That(stationJobs.TryGetJobWeight(captain, null, out var captainWeight), Is.True);
        Assert.That(stationJobs.TryGetJobWeight(engineer, null, out var engineerWeight), Is.True);
        Assert.That(stationJobs.TryGetJobWeight(passenger, null, out var passengerWeight), Is.True);
        Assert.That(captainWeight, Is.GreaterThan(engineerWeight));
        Assert.That(engineerWeight, Is.EqualTo(passengerWeight));

        await pair.SetJobPriorities((Passenger, JobPriority.Medium), (Engineer, JobPriority.High), (Captain, JobPriority.Low));
        ticker.ToggleReadyAll(true);
        await pair.Server.WaitPost(() => ticker.StartRound());
        await pair.RunTicksSync(10);

        AssertJob(pair, Captain);

        await pair.Server.WaitPost(() => ticker.RestartRound());
    }

    /// <summary>
    /// Check that map job-weight overrides are used, while jobs omitted by the map retain their default weight.
    /// </summary>
    [Test]
    public async Task MapJobWeightOverrideTest()
    {
        var pair = Pair;
        pair.Server.CfgMan.SetCVar(CCVars.GameMap, JobWeightOverrideMap);
        var ticker = pair.Server.System<ServerGameTicker>();

        var stationJobs = pair.Server.System<ServerStationJobsSystem>();
        var passenger = pair.Server.ProtoMan.Index(Passenger);
        var engineer = pair.Server.ProtoMan.Index(Engineer);
        var captain = pair.Server.ProtoMan.Index(Captain);
        var map = pair.Server.ProtoMan.Index<GameMapPrototype>(JobWeightOverrideMap);
        Assert.That(stationJobs.TryGetJobWeight(passenger, map.JobWeights, out var passengerWeight), Is.True);
        Assert.That(stationJobs.TryGetJobWeight(engineer, map.JobWeights, out var engineerWeight), Is.True);
        Assert.That(stationJobs.TryGetJobWeight(captain, map.JobWeights, out var captainWeight), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(passengerWeight, Is.EqualTo(30));
            Assert.That(engineerWeight, Is.LessThan(captainWeight));
            Assert.That(engineerWeight, Is.EqualTo(0));
        });
        Assert.That(JobUIComparer.TryCreate(pair.Server.ProtoMan, map.JobWeights, out var comparer), Is.True);
        Assert.That(comparer!.Compare(passenger, captain), Is.LessThan(0));

        await pair.Server.AddDummySessions(2);
        await pair.RunTicksSync(5);

        var players = pair.Server.PlayerMan.Sessions.Select(x => x.UserId).ToArray();
        Assert.That(players, Has.Length.EqualTo(3));

        await pair.SetJobPriorities(players[0], (Passenger, JobPriority.Medium), (Captain, JobPriority.High));
        await pair.SetJobPriorities(players[1], (Passenger, JobPriority.Never), (Engineer, JobPriority.High), (Captain, JobPriority.Medium));
        await pair.SetJobPriorities(players[2], (Passenger, JobPriority.Never), (Engineer, JobPriority.High));

        ticker.ToggleReadyAll(true);
        await pair.Server.WaitPost(() => ticker.StartRound());
        await pair.RunTicksSync(10);

        var stationData = pair.Server.EntMan.EntityQuery<StationDataComponent>().Single();
        Assert.That(stationData.JobWeights, Is.EqualTo(map.JobWeights));

        // Passenger's map weight of 30 takes precedence over the captain's default weight of 20,
        // even though this player prefers captain. Engineer has no map override and keeps its default weight.
        AssertJob(pair, Passenger, players[0]);
        AssertJob(pair, Captain, players[1]);
        AssertJob(pair, Engineer, players[2]);

        await pair.Server.WaitPost(() => ticker.RestartRound());
    }

    /// <summary>
    /// Check that jobs are preferentially given to players that have marked those jobs as higher priority.
    /// </summary>
    [Test]
    public async Task JobPriorityTest()
    {
        var pair = Pair;

        pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        var ticker = pair.Server.System<ServerGameTicker>();
        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PreRoundLobby));
        Assert.That(pair.Client.AttachedEntity, Is.Null);

        await pair.Server.AddDummySessions(5);
        await pair.RunTicksSync(5);

        var engineers = pair.Server.PlayerMan.Sessions.Select(x => x.UserId).ToList();
        var captain = engineers[3];
        engineers.RemoveAt(3);

        await pair.SetJobPriorities(captain, (Passenger, JobPriority.Never), (Captain, JobPriority.High), (Engineer, JobPriority.Medium));
        foreach (var engi in engineers)
        {
            await pair.SetJobPriorities(engi, (Passenger, JobPriority.Never), (Captain, JobPriority.Medium), (Engineer, JobPriority.High));
        }

        ticker.ToggleReadyAll(true);
        await pair.Server.WaitPost(() => ticker.StartRound());
        await pair.RunTicksSync(10);

        AssertJob(pair, Captain, captain);
        Assert.Multiple(() =>
        {
            foreach (var engi in engineers)
            {
                AssertJob(pair, Engineer, engi);
            }
        });

        await pair.Server.WaitPost(() => ticker.RestartRound());
    }
}
