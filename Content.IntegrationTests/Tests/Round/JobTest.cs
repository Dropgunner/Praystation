#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client.Praystation.UI;
using Content.Client.UserInterface.Systems.Chat;
using Content.Client.UserInterface.Systems.Alerts.Controls;
using Content.Client.UserInterface.Systems.Alerts.Widgets;
using Content.Shared.Body.Systems;
using Content.Client.Power.APC.UI;
using Content.Client.Pinpointer.UI;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.NodeGroups;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Pinpointer;
using System.Numerics;
using Robust.Client.Input;
using Robust.Shared.Timing;
using Content.Server.Praystation;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Systems;
using Content.Shared.Atmos;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Interaction;
using Content.Shared.Light;
using Content.Shared.Light.Components;
using Robust.Shared;
using Content.Client.LateJoin;
using Content.Client.Lobby.UI;
using Content.Client.UserInterface.Systems.Inventory.Widgets;
using Content.Client.UserInterface.Systems.Hotbar.Widgets;
using Content.Client.UserInterface.Systems.Storage.Controls;
using Content.Shared.Input;
using Content.Shared.Chat;
using Robust.Client.UserInterface.CustomControls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Praystation;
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
using Robust.Client.UserInterface.RichText;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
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

    [TestCase("Passenger", "back", "Default")]
    [TestCase("StationEngineer", "belt", "Separated")]
    public async Task FirstShiftShowsActualJobAndOpensEquippedStorage(string jobId, string slot, string layout)
    {
        await OverrideCVar(Side.Client, CCVars.UILayout, layout, sync: false);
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
            Assert.That(TestDescendants(firstShift).OfType<ScrollContainer>().Single().VisibleInTree, Is.False);
        });

        await ClickHudButton(firstShift.Children.OfType<Button>().Single());
        await pair.RunTicksSync(15);
        await Client.WaitAssertion(() =>
        {
            var task = Loc.GetString(FirstRoundControls.TaskKey(job));
            Assert.That(firstShift.CurrentTaskText, Is.EqualTo(task));
            var scroll = TestDescendants(firstShift).OfType<ScrollContainer>().Single();
            var lines = TestDescendants(scroll).OfType<RichTextLabel>().ToArray();
            Assert.That(lines.First().GetMessage(), Is.EqualTo(task), "Show the first objective before the key reference.");
            var input = Client.ResolveDependency<IInputManager>();
            var examine = ContentKeyFunctions.ExamineEntity;
            var cue = lines[1];
            var bindingAtStart = input.GetKeyBinding(examine);
            Assert.That(bindingAtStart.BaseKey, Is.EqualTo(Keyboard.Key.MouseLeft));
            Assert.That(bindingAtStart.Mod1, Is.EqualTo(Keyboard.Key.Shift));
            const string original = "Shift+Click";
            Assert.That(cue.GetMessage(), Is.EqualTo(Loc.GetString("praystation-controls-examine", ("keys", original))));
            Assert.That(cue.VisibleInTree, Is.True);
            Assert.That(cue.Size.Y, Is.Positive);
            Assert.That(cue.GlobalPosition.Y + cue.Size.Y, Is.LessThanOrEqualTo(scroll.GlobalPosition.Y + scroll.Size.Y));
            try
            {
                foreach (var binding in input.GetKeyBindings(examine).ToArray())
                    input.RemoveBinding(binding, markModified: false);
                Assert.That(cue.Visible, Is.False);
                input.RegisterBinding(new KeyBindingRegistration { Function = examine, BaseKey = Keyboard.Key.F10 },
                    markModified: false);
                Assert.That(cue.VisibleInTree, Is.True);
                Assert.That(cue.GetMessage(), Does.Contain("F10").And.Not.Contain(original));
            }
            finally
            {
                input.ResetBindingsFor(examine);
            }
            Assert.That(cue.GetMessage(), Does.Contain(original));
            Assert.That(scroll.Size.Y, Is.InRange(120f, 260f));
            Assert.That(scroll.Size.X, Is.LessThanOrEqualTo(280));
            Assert.That(scroll.HScrollEnabled, Is.False);
            Assert.That(lines.Any(line => line.GetMessage().Contains(Loc.GetString("praystation-controls-store"))), Is.True);
            Assert.That(lines.Any(line => line.GetMessage().Contains(Loc.GetString("praystation-controls-activate"))), Is.True);
        });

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
    public async Task AssistantCanStowStartingBoxAfterMissingTheGrid()
    {
        Pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        var ticker = Server.System<ServerGameTicker>();
        await Pair.SetJobPriorities((Passenger, JobPriority.High));
        ticker.ToggleReadyAll(true);
        await Server.WaitPost(() => ticker.StartRound());
        await Pair.RunTicksSync(15);
        AssertJob(Pair, Passenger);

        var player = ServerSession!.AttachedEntity!.Value;
        var hands = Server.System<SharedHandsSystem>();
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        await ClickHudButton(ui.GetActiveUIWidgetOrNull<InventoryGui>()!.BackpackButton);
        await Pair.RunTicksSync(10);

        var window = TestDescendants(ui.GetActiveUIWidgetOrNull<HotbarGui>()!).OfType<StorageWindow>().Single();
        var stow = TestDescendants(window).OfType<Button>().Single(b => b.Name == "StowInFreeSpace");
        var box = TestDescendants(window).OfType<ItemGridPiece>().Single(p => CEntMan.HasComponent<StorageComponent>(p.Entity));
        var serverBox = SEntMan.GetEntity(CEntMan.GetNetEntity(box.Entity));
        var backpack = SEntMan.GetEntity(CEntMan.GetNetEntity(window.StorageEntity!.Value));
        var bag = SEntMan.GetComponent<StorageComponent>(backpack);
        Assert.That(stow.Visible, Is.False);
        await ClickHudControl(box, ContentKeyFunctions.MoveStoredItem);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => Assert.That(hands.GetActiveItem(player), Is.EqualTo(serverBox)));

        // The standard survival box occupies six cells. Its center cannot sit on the far corner.
        var bounds = bag.Grid.GetBoundingBox();
        Assert.That(window.TryGetBackgroundCell(bounds.Right, bounds.Top, out var corner), Is.True);
        await ClickHudControl(window, ContentKeyFunctions.MoveStoredItem, corner);
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(hands.GetActiveItem(player), Is.EqualTo(serverBox));
            Assert.That(bag.Container.Contains(serverBox), Is.False);
        });
        Assert.That(stow.Visible, Is.True);
        Assert.That(stow.Size.X, Is.GreaterThan(30));
        await ClickHudButton(stow);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(hands.ActiveHandIsEmpty(player), Is.True);
            Assert.That(bag.Container.Contains(serverBox), Is.True);
            Assert.That(bag.StoredItems.ContainsKey(serverBox), Is.True);
        });
        Assert.That(stow.Visible, Is.False);
        await Server.WaitPost(() => ticker.RestartRound());
    }

    [Test]
    public async Task AssistantCanRecoverFromBusyHandAndStowItem()
    {
        Pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        var ticker = Server.System<ServerGameTicker>();
        await Pair.SetJobPriorities((Passenger, JobPriority.High));
        ticker.ToggleReadyAll(true);
        await Server.WaitPost(() => ticker.StartRound());
        await Pair.RunTicksSync(15);
        AssertJob(Pair, Passenger);

        var player = ServerSession!.AttachedEntity!.Value;
        var hands = Server.System<SharedHandsSystem>();
        var pens = new EntityUid[3];
        StorageComponent bag = null!;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<InventorySystem>().TryGetSlotEntity(player, "back", out var backpack), Is.True);
            bag = SEntMan.GetComponent<StorageComponent>(backpack!.Value);
            var storage = Server.System<Content.Server.Storage.EntitySystems.StorageSystem>();
            // Identical small items with no interaction when used on one another.
            for (var i = 0; i < pens.Length; i++)
            {
                pens[i] = SEntMan.SpawnAtPosition("Pen", SEntMan.GetComponent<TransformComponent>(player).Coordinates);
                Assert.That(storage.Insert(backpack.Value, pens[i], out _), Is.True);
            }
        });
        await Pair.RunTicksSync(10);

        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var hotbar = ui.GetActiveUIWidgetOrNull<HotbarGui>()!;
        await ClickHudButton(ui.GetActiveUIWidgetOrNull<InventoryGui>()!.BackpackButton);
        await Pair.RunTicksSync(10);
        var window = TestDescendants(hotbar).OfType<StorageWindow>().Single();
        var change = TestDescendants(window).OfType<Button>().Single(b => b.Name == "SwitchToEmptyHand");
        var full = TestDescendants(window).OfType<Label>().Single(l => l.Name == "HandsFull");
        ItemGridPiece Piece(int index) => TestDescendants(window).OfType<ItemGridPiece>()
            .Single(p => CEntMan.GetNetEntity(p.Entity) == SEntMan.GetNetEntity(pens[index]));
        string? Hint(ItemGridPiece piece) => ((Tooltip) piece.TooltipSupplier!(piece)!).Text;

        async Task ClickPiece(int index)
        {
            await ClickHudControl(Piece(index), ContentKeyFunctions.MoveStoredItem);
            await Pair.RunTicksSync(8);
        }

        await ClickPiece(0);
        await Client.WaitAssertion(() =>
        {
            Assert.That(change.Visible || full.Visible, Is.False);
            Assert.That(Hint(Piece(1)), Does.Contain(Loc.GetString("praystation-storage-busy")));
        });
        await ClickPiece(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(hands.GetActiveItem(player), Is.EqualTo(pens[0]));
            Assert.That(bag.Container.Contains(pens[1]), Is.True);
        });
        Assert.That(change.Visible, Is.True);
        Assert.That(full.Visible, Is.False);
        await ClickHudButton(change);
        await Pair.RunTicksSync(8);
        await Server.WaitAssertion(() => Assert.That(hands.ActiveHandIsEmpty(player), Is.True));
        var cell = Piece(1).Location.Position;
        await Client.WaitAssertion(() =>
        {
            Assert.That(change.Visible, Is.False);
            Assert.That(Hint(Piece(1)), Does.Contain("Click to take"));
        });

        await ClickPiece(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(hands.IsHolding(player, pens[0]), Is.True);
            Assert.That(hands.GetActiveItem(player), Is.EqualTo(pens[1]));
            Assert.That(bag.Container.Contains(pens[1]), Is.False);
        });
        await ClickPiece(2);
        await Client.WaitAssertion(() =>
        {
            Assert.That(change.Visible, Is.False);
            Assert.That(full.Visible, Is.True);
            Assert.That(Hint(Piece(2)), Does.Contain(full.Text));
        });

        Assert.That(window.TryGetBackgroundCell(cell.X, cell.Y, out var empty), Is.True);
        await ClickHudControl(window, ContentKeyFunctions.MoveStoredItem, empty);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(hands.ActiveHandIsEmpty(player), Is.True);
            Assert.That(hands.IsHolding(player, pens[0]), Is.True);
            Assert.That(bag.Container.Contains(pens[1]), Is.True);
            Assert.That(bag.StoredItems[pens[1]].Position, Is.EqualTo(cell));
            Assert.That(bag.Container.Contains(pens[2]), Is.True);
        });
        Assert.That(full.Visible || change.Visible, Is.False);
        await Server.WaitPost(() => ticker.RestartRound());
    }

    [TestCase("Default")]
    [TestCase("Separated")]
    public async Task AssistantSeesBleedingTextOnlyWhileBleeding(string layout)
    {
        await OverrideCVar(Side.Client, CCVars.UILayout, layout, sync: false);
        Pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        var ticker = Server.System<ServerGameTicker>();
        await Pair.SetJobPriorities((Passenger, JobPriority.High));
        ticker.ToggleReadyAll(true);
        await Server.WaitPost(() => ticker.StartRound());
        await Pair.RunTicksSync(16);
        AssertJob(Pair, Passenger);

        var body = ServerSession!.AttachedEntity!.Value;
        var blood = Server.System<BloodstreamSystem>();
        await AssertBleedingHud(expected: false);
        await Server.WaitAssertion(() => Assert.That(blood.TryModifyBleedAmount(body, 3f), Is.True));
        await Pair.RunTicksSync(8);
        await AssertBleedingHud(expected: true);
        await Server.WaitAssertion(() => Assert.That(blood.TryModifyBleedAmount(body, -100f), Is.True));
        await Pair.RunTicksSync(8);
        await AssertBleedingHud(expected: false);
        await Server.WaitPost(() => ticker.RestartRound());

        async Task AssertBleedingHud(bool expected)
        {
            await Client.WaitAssertion(() =>
            {
                var hud = Client.ResolveDependency<IUserInterfaceManager>().GetActiveUIWidgetOrNull<AlertsUI>()!;
                var bleed = hud.AlertContainer.Children.OfType<AlertControl>()
                    .SingleOrDefault(control => control.Alert.ID == "Bleed");
                if (expected)
                {
                    Assert.That(bleed?.HudLabel?.Text, Is.EqualTo(Loc.GetString("praystation-alert-bleeding")));
                    Assert.That(bleed!.HudLabel!.VisibleInTree, Is.True);
                    Assert.That(bleed.HudLabel.Size.X, Is.GreaterThan(20), "The text needs space to render.");
                }
                else
                {
                    Assert.That(bleed, Is.Null, "There must not be a stale bleeding label.");
                }
            });
        }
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

    [Test]
    public void JointHandoffReplyRequiresAnExplicitChoice()
    {
        static HandoffResult Parse(string? response) => LocalHandoff.ParseReply(
            System.Text.Json.JsonSerializer.Serialize(new { done = true, done_reason = "stop", response }));

        Assert.That(Parse("\"offer\""), Is.EqualTo(HandoffResult.Offer));
        Assert.That(Parse("\"hold\""), Is.EqualTo(HandoffResult.Hold));
        Assert.That(Parse("offer"), Is.EqualTo(HandoffResult.Failed));
        Assert.That(Parse(null), Is.EqualTo(HandoffResult.Failed));
    }

    [Test, Explicit("Requires local Qwen on loopback")]
    public Task JointPracticeWithLocalQwen() => RunPractice("joint", live: true);

    [TestCase("breaker")]
    [TestCase("switch")]
    [TestCase("joint")]
    [TestCase("joint", true)]
    public Task PrivateEngineerPracticeStartsDarkAndWorksWithNormalControls(string fault, bool deny = false)
        => RunPractice(fault, deny);

    [Test]
    public async Task JointPracticeExamineShowsOnlyAvailableRequest()
    {
        var ticker = await StartPracticeRound("joint");
        var decision = new TaskCompletionSource<HandoffResult>();
        var calls = 0;
        await Server.WaitPost(() => Server.System<EngineerPracticeSystem>().Decide = _ =>
        {
            calls++;
            return decision.Task;
        });
        await JoinPractice();
        var player = ServerSession!.AttachedEntity!.Value;
        var assistant = SEntMan.AllEntities<PowerDrillAssistantComponent>().Single().Owner;
        var target = SEntMan.GetNetEntity(assistant);
        var origin = SEntMan.GetComponent<TransformComponent>(player).Coordinates;
        var transform = Server.System<SharedTransformSystem>();

        // The headless viewport has zero area. Keep the server's visibility and interaction checks intact.
        await Client.WaitPost(() => CEntMan.GetComponent<Content.Shared.Examine.ExaminerComponent>(
            Client.AttachedEntity!.Value).CheckInRangeUnOccluded = false);

        async Task Examine(bool available, string context)
        {
            await SendInput(ContentKeyFunctions.ExamineEntity, 3, target);
            await Client.WaitAssertion(() =>
            {
                var root = Client.ResolveDependency<IUserInterfaceManager>().ModalRoot;
                var popup = TestDescendants(root).Single(c => c.Name == "ExaminePopupVbox");
                var labels = popup.Children.OfType<RichTextLabel>().ToArray();
                var keys = labels.SelectMany(label => label.Nodes).Where(node => node.Name == "keybind").ToArray();
                Assert.That(keys, Has.Length.EqualTo(available ? 1 : 0), context);
                if (!available)
                    return;

                Assert.That(labels.Any(label => label.VisibleInTree && label.Text!.Contains("ask for a handoff")), Is.True);
                var tags = Client.ResolveDependency<MarkupTagManager>();
                Assert.That(tags.TryGetMarkupTagHandler("keybind", Content.Client.Examine.ExamineSystem.ExamineTags,
                    out var handler), Is.True);
                var input = Client.ResolveDependency<IInputManager>();
                var use = EngineKeyFunctions.Use;
                try
                {
                    foreach (var binding in input.GetKeyBindings(use).ToArray())
                        input.RemoveBinding(binding, markModified: false);
                    var remap = input.RegisterBinding(new KeyBindingRegistration { Function = use, BaseKey = Keyboard.Key.F10 },
                        markModified: false);
                    Assert.That(handler!.TextBefore(keys.Single()), Is.EqualTo(remap.GetKeyString()));
                }
                finally
                {
                    input.ResetBindingsFor(use);
                }
            });
        }

        async Task AssertNoOpenRequest(string context) => await Client.WaitAssertion(() =>
        {
            var root = Client.ResolveDependency<IUserInterfaceManager>().ModalRoot;
            Assert.That(TestDescendants(root).OfType<RichTextLabel>().Any(label =>
                label.VisibleInTree && label.Text?.Contains("ask for a handoff") == true), Is.False, context);
        });

        await Examine(true, "initial");
        await Server.WaitAssertion(() =>
        {
            var bystander = SEntMan.SpawnAtPosition("MobHuman", origin);
            var text = Server.System<Content.Server.Examine.ExamineSystem>().GetExamineText(assistant, bystander);
            Assert.That(text.ToMarkup(), Does.Not.Contain("ask for a handoff"));
            transform.SetCoordinates(player, origin.Offset(new Vector2(-2f, 0f)));
            Assert.That(Server.System<SharedInteractionSystem>().InRangeUnobstructed(player, assistant), Is.False);
        });
        await Pair.RunTicksSync(8);
        await AssertNoOpenRequest("walked out of reach without examining again");
        await Examine(false, "out of reach");
        await Server.WaitPost(() => transform.SetCoordinates(player, origin));
        await Pair.RunTicksSync(8);
        EntityUid map = default;
        await Server.WaitPost(() => map = SEntMan.SpawnAtPosition("HandheldStationMapUnpowered", origin));
        await Pair.RunTicksSync(8);
        await SendInput(EngineKeyFunctions.Use, 2, SEntMan.GetNetEntity(map));
        var hands = Server.System<SharedHandsSystem>();
        Assert.That(hands.GetActiveItem(player), Is.EqualTo(map));
        await Examine(false, "occupied hand");
        await SendInput(ContentKeyFunctions.SwapHands, 2);
        await Examine(true, "back in reach with an empty hand");
        await SendInput(ContentKeyFunctions.SwapHands, 2);
        Assert.That(hands.GetActiveItem(player), Is.EqualTo(map));
        await AssertNoOpenRequest("switched to a full hand without examining again");
        await SendInput(ContentKeyFunctions.SwapHands, 2);
        await Examine(true, "empty hand again");
        var input = Client.ResolveDependency<IInputManager>();
        try
        {
            await Client.WaitPost(() =>
            {
                foreach (var binding in input.GetKeyBindings(EngineKeyFunctions.Use).ToArray())
                    input.RemoveBinding(binding, markModified: false);
            });
            await Pair.RunTicksSync(4);
            await AssertNoOpenRequest("primary interaction unbound");
        }
        finally
        {
            await Client.WaitPost(() => input.ResetBindingsFor(EngineKeyFunctions.Use));
        }
        await Examine(true, "primary interaction bound again");
        var combat = Server.System<Content.Shared.CombatMode.SharedCombatModeSystem>();
        await Server.WaitPost(() => combat.SetInCombatMode(player, true));
        await Pair.RunTicksSync(8);
        await AssertNoOpenRequest("primary interaction blocked by combat mode");
        await Examine(false, "still in combat mode");
        await Server.WaitPost(() => combat.SetInCombatMode(player, false));
        await Pair.RunTicksSync(8);
        await Examine(true, "normal interaction restored");
        var tube = hands.GetActiveItem(assistant)!.Value;
        Assert.That(calls, Is.Zero);
        await SendInput(EngineKeyFunctions.Use, 2, target);
        Assert.That(calls, Is.EqualTo(1));
        await AssertNoOpenRequest("request sent without examining again");
        await Examine(false, "pending");
        decision.SetResult(HandoffResult.Offer);
        await Pair.RunTicksSync(8);
        Assert.That(hands.IsHolding(assistant, tube), Is.False);
        await Examine(false, "released");
        Assert.That(calls, Is.EqualTo(1));
        await Server.WaitPost(() => ticker.RestartRound());
    }

    [Test]
    public async Task JointPracticeExplainsOccupiedHandWithoutRequestingTube()
    {
        var ticker = await StartPracticeRound("joint");
        var calls = 0;
        await Server.WaitPost(() => Server.System<EngineerPracticeSystem>().Decide = _ =>
        {
            calls++;
            return Task.FromResult(HandoffResult.Offer);
        });
        await JoinPractice();

        var player = ServerSession!.AttachedEntity!.Value;
        var assistant = SEntMan.AllEntities<PowerDrillAssistantComponent>().Single().Owner;
        var target = SEntMan.GetNetEntity(assistant);
        var hands = Server.System<SharedHandsSystem>();
        var tube = hands.GetActiveItem(assistant)!.Value;
        EntityUid map = default;
        await Server.WaitPost(() => map = SEntMan.SpawnAtPosition("HandheldStationMapUnpowered",
            SEntMan.GetComponent<TransformComponent>(player).Coordinates));
        await Pair.RunTicksSync(8);
        await SendInput(EngineKeyFunctions.Use, 2, SEntMan.GetNetEntity(map));
        Assert.That(hands.GetActiveItem(player), Is.EqualTo(map));

        async Task AssertHint(int count) => await Client.WaitAssertion(() =>
        {
            var labels = Client.System<Content.Client.Popups.PopupSystem>().WorldLabels;
            var message = Loc.GetString("praystation-joint-hand-busy");
            var matching = labels.Where(label => label.Text.StartsWith(message, System.StringComparison.Ordinal)).ToArray();
            Assert.That(matching, Has.Length.EqualTo(count));
            if (count > 0)
            {
                var position = CEntMan.GetComponent<TransformComponent>(CEntMan.GetEntity(target)).Coordinates;
                Assert.That(matching.Single().InitialPos, Is.EqualTo(position));
                Assert.That(matching.Single().Repeats, Is.EqualTo(1));
            }
        });

        // An unrelated target must not reveal the Assistant interaction.
        var grid = SEntMan.GetComponent<TransformComponent>(assistant).GridUid;
        var fixture = SEntMan.AllEntities<PoweredLightComponent>().Single(e =>
            SEntMan.GetComponent<TransformComponent>(e.Owner).GridUid == grid).Owner;
        await SendInput(EngineKeyFunctions.Use, 2, SEntMan.GetNetEntity(fixture));
        await AssertHint(0);

        await SendInput(EngineKeyFunctions.Use, 2, target);
        Assert.That(calls, Is.Zero);
        Assert.That(hands.GetActiveItem(player), Is.EqualTo(map));
        Assert.That(hands.GetActiveItem(assistant), Is.EqualTo(tube));
        await AssertHint(1);

        await SendInput(ContentKeyFunctions.SwapHands, 2);
        Assert.That(hands.GetActiveItem(player), Is.Null);
        await SendInput(EngineKeyFunctions.Use, 2, target);
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(hands.IsHolding(assistant, tube), Is.False);
        await Client.WaitAssertion(() =>
        {
            var chat = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
            Assert.That(chat.History.Any(entry => entry.Msg.Message == Loc.GetString("praystation-joint-offered")), Is.True);
        });

        // The original hint is still on screen, but the completed handoff must not repeat it.
        await SendInput(ContentKeyFunctions.SwapHands, 2);
        Assert.That(hands.GetActiveItem(player), Is.EqualTo(map));
        await SendInput(EngineKeyFunctions.Use, 2, target);
        await AssertHint(1);
        Assert.That(calls, Is.EqualTo(1));
        await Server.WaitPost(() => ticker.RestartRound());
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task JointPracticeRejoinIgnoresPreviousOffer(bool disconnect)
    {
        var ticker = await StartPracticeRound("joint");
        var practice = Server.System<EngineerPracticeSystem>();
        var hands = Server.System<SharedHandsSystem>();

        async Task<(EntityUid Assistant, EntityUid Bulb)> RequestTube(TaskCompletionSource<HandoffResult> decision)
        {
            var requested = false;
            await Server.WaitPost(() => practice.Decide = _ =>
            {
                requested = true;
                return decision.Task;
            });
            await JoinPractice();
            var assistants = SEntMan.AllEntities<PowerDrillAssistantComponent>();
            Assert.That(assistants, Has.Length.EqualTo(1), "Each joint spawn should stage a fresh Assistant.");
            var assistant = assistants.Single().Owner;
            var bulb = hands.GetActiveItem(assistant)!.Value;
            await SendInput(EngineKeyFunctions.Use, 2, SEntMan.GetNetEntity(assistant));
            Assert.That(requested, Is.True);
            return (assistant, bulb);
        }

        await Server.WaitAssertion(() =>
        {
            // The test station has only one Engineer slot.
            var station = Server.System<ServerStationSystem>().GetStations().Single().Owner;
            Assert.That(Server.System<ServerStationJobsSystem>().TrySetJobSlot(station, Engineer.Id, 2), Is.True);
        });
        await Pair.RunTicksSync(10);

        var previous = new TaskCompletionSource<HandoffResult>();
        var first = await RequestTube(previous);
        var original = ServerSession!;
        var trainee = original.AttachedEntity;
        var board = SEntMan.GetComponent<TransformComponent>(first.Assistant).MapUid;
        Assert.That(board, Is.Not.Null);
        if (disconnect)
            await Pair.Disconnect("Leave joint practice with a request pending");
        else
            await Server.WaitPost(() => ticker.Respawn(original));
        await Pair.RunTicksSync(16);
        Assert.That(SEntMan.EntityExists(first.Assistant), Is.False);
        Assert.That(SEntMan.EntityExists(board), Is.False);

        if (disconnect)
        {
            Assert.That(Client.NetMan.IsConnected, Is.False);
            Assert.That(original.Status, Is.EqualTo(Robust.Shared.Enums.SessionStatus.Disconnected));
            Assert.That(Server.PlayerMan.Sessions, Is.Empty);
            // Reconnecting to a deleted body follows the normal observer rules.
            Client.SetConnectTarget(Server);
            await Client.WaitPost(() => Client.ResolveDependency<IClientNetManager>().ClientConnect(null!, 0, original.Name));
            await Pair.RunTicksSync(20);
            Assert.That(ServerSession, Is.Not.SameAs(original));
            Assert.That(ServerSession!.UserId, Is.EqualTo(original.UserId));
            Assert.That(SEntMan.HasComponent<Content.Shared.Ghost.Components.GhostComponent>(
                ServerSession.AttachedEntity), Is.True);
            await Pair.Disconnect("Leave as observer");
            await Pair.RunTicksSync(16);
            Assert.That(Server.PlayerMan.Sessions, Is.Empty);

            // The harness assigns a fresh user to an unnamed connection.
            await Pair.Connect();
            await Pair.RunTicksSync(20);
            Assert.That(ServerSession, Is.Not.SameAs(original));
            Assert.That(ServerSession!.UserId, Is.Not.EqualTo(original.UserId));
        }

        var current = new TaskCompletionSource<HandoffResult>();
        var second = await RequestTube(current);
        Assert.That(ServerSession!.AttachedEntity, Is.Not.EqualTo(trainee));
        Assert.That(second.Bulb, Is.Not.EqualTo(first.Bulb));
        var newBoard = SEntMan.GetComponent<TransformComponent>(second.Assistant).MapUid;
        Assert.That(newBoard, Is.Not.EqualTo(board));
        var fixture = SEntMan.AllEntities<PoweredLightComponent>().Single(e =>
            SEntMan.GetComponent<TransformComponent>(e.Owner).MapUid == newBoard).Owner;
        previous.SetResult(HandoffResult.Offer);
        await Pair.RunTicksSync(8);
        Assert.That(hands.IsHolding(second.Assistant, second.Bulb), Is.True);
        Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.False);
        current.SetResult(HandoffResult.Offer);
        await Pair.RunTicksSync(8);
        Assert.That(hands.IsHolding(second.Assistant, second.Bulb), Is.False);
        await Server.WaitPost(() => ticker.RestartRound());
    }

    private async Task<ServerGameTicker> StartPracticeRound(string fault)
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
        return ticker;
    }

    private async Task JoinPractice()
    {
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
    }

    [TestCase(false)]
    [TestCase(true)]
    public Task InterviewStartsAtDeskAndEndsWithCredit(bool share) => RunPractice("interview", share: share);

    [Test, Explicit("Requires local Qwen on loopback")]
    public Task InterviewWithLocalQwen() => RunPractice("interview", live: true, share: true);

    [Test, Explicit("Run only with local Ollama stopped")]
    public Task InterviewSpeechOffline() =>
        RunPractice("interview", live: true, share: true, deny: true, speech: "Mira, may I have the spare tube?");

    [Test]
    public void InterviewSpeechVeto()
    {
        foreach (var line in new[] { "Clerk, hand me the tube.", "Mira, do not give me the tube.",
                     "Mira, he said give me the tube.", "Mira, ‘pass the tube’", "Mira, maybe.", "Mira, where is the tube?" })
            Assert.That(SpeechChoice.Evaluate(line, true, false), Is.Null);
        Assert.That(SpeechChoice.Evaluate("Please pass it.", false, false), Is.Null);
    }

    [TestCase("Mira, may I have the spare tube?")]
    [TestCase("Sure, I could use that one please.")]
    [TestCase("Can you give me the bulb?")]
    [TestCase("Mira, can you give me the lightbulb?")]
    [Explicit("Requires private loopback Qwen")]
    public Task InterviewLocalSpeech(string request) =>
        RunPractice("interview", live: true, share: true, speech: request);

    private async Task RunPractice(string fault, bool deny = false, bool live = false, bool share = false, string? speech = null)
    {
        var request = new TaskCompletionSource<HandoffResult>();
        var calls = 0;
        var interview = fault == "interview";
        var cooperative = fault == "joint" || interview;
        if (cooperative && !live)
        {
            await Server.WaitPost(() => Server.System<EngineerPracticeSystem>().Decide = on =>
            {
                calls++;
                Assert.That(on, Is.False);
                if (deny && calls == 1)
                    return Task.FromResult(HandoffResult.Hold);
                if (deny && calls == 2)
                    return Task.FromResult(HandoffResult.Failed);
                return request.Task;
            });
        }
        var ticker = await StartPracticeRound(fault);
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var history = ui.GetUIController<ChatUIController>();
        bool Received(string key) => history.History.Any(entry => entry.Msg.Message == Loc.GetString(key));
        DefaultWindow? Form() => ui.WindowRoot.Children.OfType<DefaultWindow>().SingleOrDefault(w => w.Name == "InterviewCredit");
        Button GuideToggle() => TestDescendants(ui.ActiveScreen!).OfType<Button>().Single(b => b.Name == "InterviewToggle");
        async Task Guide(string? expected, EntityUid? target = null, bool outlined = true)
        {
            await Client.WaitAssertion(() =>
            {
                var label = TestDescendants(ui.ActiveScreen!).OfType<RichTextLabel>().Single(l => l.Name == "InterviewStep");
                Assert.That(label.VisibleInTree, Is.EqualTo(expected != null), expected);
                if (expected != null)
                {
                    var message = label.GetMessage();
                    Assert.That(message, Does.Contain(Loc.GetString($"praystation-guide-{expected}")));
                    Assert.That(message, Does.Not.Contain("[bold]").And.Not.Contain("[color").And.Not.Contain("[/"));
                    if (expected == "ask")
                        Assert.That(message, Does.Contain("Get the recruitment office lights back on").And.Contain("Click"));
                    if (expected == "credit")
                        Assert.That(message, Does.Contain("Lights restored"));
                }
                if (target == null)
                    return;

                var uid = CEntMan.GetEntity(SEntMan.GetNetEntity(target.Value));
                Assert.That(Client.System<Robust.Client.GameObjects.SpriteSystem>().TryGetPostShader(uid,
                    "interview-step", out _), Is.EqualTo(outlined), expected);
            });
        }

        if (interview)
        {
            await Pair.Disconnect("Enter through the interview's no-lobby connection");
            await OverrideCVar(Side.Server, CVars.NetMaxConnections, 1, sync: false);
            await OverrideCVar(Side.Server, CCVars.GameLobbyEnabled, false, sync: false);
            await Pair.Connect();
            await Pair.RunTicksSync(2 * Server.ResolveDependency<IGameTiming>().TickRate);
            AssertJob(Pair, Engineer);
            await Client.WaitAssertion(() =>
            {
                Assert.That(ui.ActiveScreen, Is.Not.InstanceOf<LobbyGui>());
                Assert.That(ui.WindowRoot.Children.OfType<LateJoinGui>(), Is.Empty);
                Assert.That(Received("praystation-interview-question"), Is.True);
                Assert.That(Received("praystation-interview-assessment"), Is.False);
                Assert.That(Form(), Is.Null);
            });
        }
        else
            await JoinPractice();

        await Guide(null);
        EntityUid fixture = default, assistant = default, bulb = default, powerPanel = default;
        var hands = Server.System<SharedHandsSystem>();
        await Server.WaitAssertion(() =>
        {
            var player = Server.PlayerMan.SessionsDict[Client.User!.Value].AttachedEntity!.Value;
            var grid = SEntMan.GetComponent<TransformComponent>(player).GridUid;
            Assert.That(grid, Is.Not.Null);
            var contents = SEntMan.EntityQuery<MetaDataComponent, TransformComponent>(true)
                .Where(e => e.Item2.GridUid == grid).ToArray();
            fixture = contents.Single(e => e.Item1.EntityPrototype?.ID == "Poweredlight").Item1.Owner;
            Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.EqualTo(interview));
            powerPanel = contents.Single(e => e.Item1.EntityPrototype?.ID == "APCBasic").Item1.Owner;
            var prototype = interview ? "PraystationApplicant" : "PraystationPowerDrillAssistant";
            var helpers = contents.Where(e => e.Item1.EntityPrototype?.ID == prototype).ToArray();
            if (!cooperative)
            {
                Assert.That(helpers, Is.Empty);
                return;
            }

            assistant = helpers.Single().Item1.Owner;
            if (!interview)
                bulb = hands.GetActiveItem(assistant)!.Value;
        });

        var fixtureNet = SEntMan.GetNetEntity(fixture);
        async Task AssertClientLight(PoweredLightState expected) => await Client.WaitAssertion(() =>
        {
            var lamp = CEntMan.GetEntity(fixtureNet);
            Assert.That(CEntMan.EntityExists(lamp), Is.True);
            Assert.That(Client.System<SharedAppearanceSystem>().TryGetData<PoweredLightState>(
                lamp, PoweredLightVisuals.BulbState, out var state), Is.True);
            Assert.That(state, Is.EqualTo(expected));
            var light = CEntMan.GetComponent<Robust.Client.GameObjects.PointLightComponent>(lamp);
            Assert.That(light.Enabled, Is.EqualTo(expected == PoweredLightState.On));
        });

        if (interview)
        {
            await AssertClientLight(PoweredLightState.On);
            var applicant = ServerSession!.AttachedEntity!.Value;
            async Task CheckOfficeAir() => await Server.WaitAssertion(() =>
            {
                var atmos = Server.System<AtmosphereSystem>();
                var xform = SEntMan.GetComponent<TransformComponent>(applicant);
                var air = atmos.GetTileMixture(applicant)!;
                var damage = Server.System<DamageableSystem>().GetTotalDamage(applicant);
                TestContext.Out.WriteLine($"Office {Server.ResolveDependency<IGameTiming>().CurTime} kPa={air.Pressure} O2={air.GetMoles(Gas.Oxygen)} damage={damage}");
                Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(applicant));
                Assert.That(Server.System<MobStateSystem>().IsAlive(applicant), Is.True);
                Assert.That(Server.System<RespiratorSystem>().IsBreathing(applicant), Is.True);
                Assert.That(damage.Float(), Is.Zero);

                // Check every interior tile, including the desk and both applicants' positions.
                for (var x = -1; x <= 2; x++)
                for (var y = -1; y <= 1; y++)
                {
                    var tile = atmos.GetTileMixture(xform.GridUid, xform.MapUid, new Vector2i(x, y));
                    Assert.That(tile, Is.Not.Null, $"Office tile {x},{y}");
                    Assert.That(tile!.Immutable, Is.False);
                    Assert.That(tile.Pressure, Is.InRange(85f, 115f));
                    Assert.That(tile.GetMoles(Gas.Oxygen), Is.GreaterThan(19f));
                }
            });
            await CheckOfficeAir();
            Assert.That(hands.GetActiveItem(assistant), Is.Null);
            await Pair.RunTicksSync(5 * Server.ResolveDependency<IGameTiming>().TickRate);
            await Client.WaitAssertion(() =>
            {
                Assert.That(Received("praystation-interview-assessment"), Is.True);
                Assert.That(Received("praystation-interview-spare"), Is.True);
                Assert.That(Form(), Is.Null);
            });
            bulb = hands.GetActiveItem(assistant)!.Value;
            Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.False);
            await CheckOfficeAir();
            if (!live && !share)
            {
                // Leave the power off for a slow first attempt, then complete the same connected repair.
                for (var minute = 0; minute < 5; minute++)
                {
                    await Pair.RunSeconds(60);
                    await CheckOfficeAir();
                }
                await AssertClientLight(PoweredLightState.Empty);
            }
            // Headless view bounds are empty. The server still checks visibility and reach.
            await Client.WaitPost(() => CEntMan.GetComponent<Content.Shared.Examine.ExaminerComponent>(
                Client.AttachedEntity!.Value).CheckInRangeUnOccluded = false);
            await Pair.RunTicksSync(3);
            await Guide("ask", assistant);
            await ClickHudButton(GuideToggle());
            await Guide(null, assistant, false);
            await ClickHudButton(GuideToggle());
            await Guide("ask", assistant);
            await SendInput(ContentKeyFunctions.ExamineEntity, 3, SEntMan.GetNetEntity(assistant));
            await Client.WaitAssertion(() => Assert.That(TestDescendants(ui.ModalRoot).OfType<RichTextLabel>()
                .Any(label => label.VisibleInTree && label.Text?.Contains("ask for a handoff") == true), Is.True));
        }

        if (cooperative)
        {
            await AssertClientLight(PoweredLightState.Empty);
            async Task Ask() => await SendInput(EngineKeyFunctions.Use, 2, SEntMan.GetNetEntity(assistant));
            var chat = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
            var start = chat.History.Count;
            async Task AssertReceived(string key, int count = 1) => await Client.WaitAssertion(() =>
            {
                var message = Loc.GetString(key);
                Assert.That(chat.History.Skip(start).Count(entry => entry.Msg.Message == message), Is.EqualTo(count), key);
            });

            async Task AwaitReply(string key)
            {
                var seen = false;
                for (var i = 0; i < 210 && !seen; i++)
                {
                    await Task.Delay(100);
                    await Pair.RunTicksSync(1);
                    await Client.WaitPost(() => seen = Received(key));
                }
                await AssertReceived(key);
            }

            async Task Speak(string line)
            {
                await Client.WaitAssertion(() =>
                {
                    var box = chat.Chats.Single(c => c.Main && c.VisibleInTree);
                    box.Focus(ChatSelectChannel.Local);
                    var edit = box.ChatInput.Input;
                    Assert.That(ui.KeyboardFocused, Is.SameAs(edit));
                    edit.InsertAtCursor(line);
                    Assert.That(edit.Text, Is.EqualTo(line));
                    var input = Client.ResolveDependency<IInputManager>();
                    input.KeyDown(new KeyEventArgs(Keyboard.Key.Return, false, false, false, false, false, 0));
                    input.KeyUp(new KeyEventArgs(Keyboard.Key.Return, false, false, false, false, false, 0));
                    Assert.That(edit.Text, Is.Empty);
                });
                await Pair.RunTicksSync(8);
            }

            var practice = Server.System<EngineerPracticeSystem>();
            if (speech == null)
                await Ask();
            else
            {
                await Server.WaitPost(() =>
                {
                    practice.Decide = _ => throw new AssertionException("Unexpected click");
                    practice.ChooseSpeech = async (turn, cancel) =>
                    {
                        TestContext.Out.WriteLine($"Speech turn {++calls} candidate={turn.Candidate} provider=loopback");
                        var result = await LocalHandoff.Choose(turn, cancel);
                        TestContext.Out.WriteLine($"Speech turn {calls} model={result}");
                        return result;
                    };
                });
                if (speech.StartsWith("Mira"))
                {
                    await Speak("Mira, ‘give me the bulb’");
                    await Pair.RunSeconds(2);
                    await Speak("Clerk, may I have the spare tube?");
                    await Pair.RunSeconds(2);
                    Assert.That(calls, Is.Zero);
                    Assert.That(hands.IsHolding(assistant, bulb), Is.True);
                }
                await Speak(speech);
                Assert.That(calls, Is.EqualTo(1));
                if (deny)
                {
                    await AwaitReply("praystation-joint-failed");
                    await Pair.RunSeconds(21);
                    Assert.That(hands.IsHolding(assistant, bulb), Is.True);
                    await AssertClientLight(PoweredLightState.Empty);
                    await OverrideCVar(Side.Server, CCVars.GameLobbyEnabled, true, sync: false);
                    await Server.WaitPost(() => ticker.RestartRound());
                    return;
                }
            }
            if (!live)
            {
                Assert.That(calls, Is.EqualTo(1));
                Assert.That(hands.IsHolding(assistant, bulb), Is.True);
                if (deny)
                {
                    await AssertReceived("praystation-joint-held");
                    await AssertClientLight(PoweredLightState.Empty);
                    await Ask();
                    await AssertReceived("praystation-joint-failed");
                    await AssertReceived("praystation-joint-held");
                    Assert.That(hands.IsHolding(assistant, bulb), Is.True);

                    start = chat.History.Count;
                    await Ask();
                    await Ask();
                    Assert.That(calls, Is.EqualTo(3));
                    await AssertReceived("praystation-joint-pending");
                    await Pair.RunTicksSync(Server.ResolveDependency<IGameTiming>().TickRate * 21);
                    request.SetResult(HandoffResult.Offer); // Late offer after both the legacy timer and the request deadline.
                    await Pair.RunTicksSync(8);
                    await AssertReceived("praystation-joint-expired");
                    await AssertReceived("praystation-joint-offered", 0);
                    await AssertClientLight(PoweredLightState.Empty);
                    await Server.WaitAssertion(() =>
                    {
                        Assert.That(hands.IsHolding(assistant, bulb), Is.True);
                        Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.False);
                    });
                    await Server.WaitPost(() => ticker.RestartRound());
                    return;
                }
                if (interview)
                    await Guide("waiting", assistant, false);
                request.SetResult(HandoffResult.Offer);
            }
            else
            {
                for (var i = 0; i < 210 && hands.IsHolding(assistant, bulb); i++)
                {
                    await Task.Delay(100);
                    await Pair.RunTicksSync(1);
                }
            }
            await Pair.RunTicksSync(8);
            Assert.That(hands.IsHolding(assistant, bulb), Is.False, "No authorized offer was observed.");
            await AssertReceived("praystation-joint-offered");
            if (interview)
                await Guide("pickup", bulb);
            if (speech != null)
            {
                TestContext.Out.WriteLine("Speech turn 1 verified tube on floor");
                await Pair.RunSeconds(2);
                await Speak("Where did you put it?");
                Assert.That(calls, Is.EqualTo(2));
                await AwaitReply("praystation-interview-location");
            }
            await SendInput(EngineKeyFunctions.Use, 2, SEntMan.GetNetEntity(bulb));
            Assert.That(hands.IsHolding(ServerSession!.AttachedEntity!.Value, bulb), Is.True);
            if (speech != null)
            {
                await Pair.RunSeconds(2);
                await Speak("Mira, where is the tube?");
                Assert.That(calls, Is.EqualTo(2), "No location answer after pickup");
                await AssertReceived("praystation-interview-location");
            }
            if (interview)
                await Guide("install", fixture);
            await SendInput(EngineKeyFunctions.Use, 2, fixtureNet);
            await AssertClientLight(PoweredLightState.Off);
            if (interview)
                await Client.WaitAssertion(() => Assert.That(Form(), Is.Null));
            await Server.WaitAssertion(() =>
            {
                Assert.That(Server.System<Content.Shared.Light.EntitySystems.SharedPoweredLightSystem>().GetBulb(fixture),
                    Is.EqualTo(bulb));
                Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.False);
            });
        }
        if (interview)
            await Guide("breaker", powerPanel);
        await SendInput(ContentKeyFunctions.ActivateItemInWorld, 2, SEntMan.GetNetEntity(powerPanel));
        await Pair.RunTicksSync(10);

        Button breaker = null!;
        ApcMenu panel = null!;
        await Client.WaitAssertion(() =>
        {
            panel = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<ApcMenu>().Single();
            breaker = TestDescendants(panel).OfType<Button>().Single(button => button.Name == "BreakerButton");
            Assert.That(breaker.Disabled, Is.False);
            Assert.That(TestDescendants(panel).OfType<Label>().Single(label => label.Name == "BreakerState").Text, Is.EqualTo(Loc.GetString(
                fault != "switch" ? "apc-menu-breaker-off" : "apc-menu-breaker-on")));
        });
        if (fault != "switch")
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
        if (cooperative)
            await AssertClientLight(PoweredLightState.On);
        if (interview)
        {
            // Let the player see the repair before the centered credit form appears.
            await Client.WaitAssertion(() =>
            {
                Assert.That(Form(), Is.Null, "The credit form covered the newly lit office.");
                Assert.That(Received("praystation-interview-credit"), Is.False);
            });
            if (!share)
            {
                // A brief flash must not produce a credit form in a dark office.
                await ClickHudButton(breaker);
                await Pair.RunSeconds(2);
                await AssertClientLight(PoweredLightState.Off);
                await Client.WaitAssertion(() => Assert.That(Form(), Is.Null));
                await ClickHudButton(breaker);
                await Pair.RunTicksSync(20);
                await AssertClientLight(PoweredLightState.On);
            }
            await Pair.RunSeconds(2);
            await AssertClientLight(PoweredLightState.On);
            await Guide("credit");
            if (!share)
            {
                var clerk = SEntMan.EntityQuery<InterviewClerkComponent>().Single().Owner;
                await Client.WaitPost(() => Form()!.Close());
                await Pair.RunTicksSync(8);
                await Client.WaitAssertion(() =>
                {
                    Assert.That(Form(), Is.Null);
                    Assert.That(Received("praystation-interview-end"), Is.False);
                    Assert.That(Received("praystation-interview-reopen"), Is.True);
                });
                await Client.WaitPost(() => panel.Close());
                await SendInput(EngineKeyFunctions.MoveUp, 5);
                await SendInput(EngineKeyFunctions.MoveLeft, 4);
                await SendInput(EngineKeyFunctions.Use, 2, SEntMan.GetNetEntity(clerk));
                await Client.WaitAssertion(() => Assert.That(Form()?.VisibleInTree, Is.True, "Could not reopen the form."));
            }
            Button answer = null!;
            await Client.WaitAssertion(() =>
            {
                Assert.That(Received("praystation-interview-credit"), Is.True);
                var form = Form();
                Assert.That(form?.VisibleInTree, Is.True);
                var text = Loc.GetString(share ? "praystation-interview-share" : "praystation-interview-take");
                answer = TestDescendants(form!).OfType<Button>().Single(b => b.Text == text);
            });
            await ClickHudButton(answer);
            await Pair.RunTicksSync(10);
            await Guide(null);
            await Client.WaitAssertion(() =>
            {
                Assert.That(Form(), Is.Null);
                Assert.That(history.History.Count(e => e.Msg.Message == Loc.GetString("praystation-interview-reopen")),
                    Is.EqualTo(share ? 0 : 1));
                Assert.That(Received("praystation-interview-shared"), Is.EqualTo(share));
                Assert.That(Received("praystation-interview-solo"), Is.EqualTo(!share));
                Assert.That(Received("praystation-interview-end"), Is.True);
            });
            await OverrideCVar(Side.Server, CCVars.GameLobbyEnabled, true, sync: false);
        }
        await Server.WaitPost(() => ticker.RestartRound());
    }

    [Test]
    public async Task RoomPinDoesNotLeakAcrossMapsOrRoundRestart()
    {
        Pair.Server.CfgMan.SetCVar(CCVars.GameMap, _map);
        var ticker = Server.System<ServerGameTicker>();
        ticker.ToggleReadyAll(true);
        await Server.WaitPost(() => ticker.StartRound());
        await Pair.RunTicksSync(16);

        EntityUid firstGrid = default, secondGrid = default, beacon = default;
        await Client.WaitAssertion(() =>
        {
            firstGrid = CEntMan.Spawn(null);
            secondGrid = CEntMan.Spawn(null);
            beacon = CEntMan.Spawn(null);
            var beaconId = CEntMan.GetNetEntity(beacon);
            CEntMan.AddComponent<NavMapComponent>(firstGrid).Beacons.Add(beaconId,
                new NavMapSystem.NavMapBeacon(beaconId, Color.Green, "Engineering", Vector2.One));

            var pins = Client.System<Content.Client.Pinpointer.ClientStationMapPinSystem>();
            pins.Remember(firstGrid, beaconId);
            Assert.That(pins.Read(firstGrid), Is.EqualTo(beaconId));
            var window = new StationMapWindow();
            window.Set("Different station", secondGrid, null, rememberDestination: true);
            Assert.That(window.FindControl<NavMapControl>("NavMapScreen").TrackedCoordinates, Is.Empty);
            Assert.That(pins.Read(firstGrid), Is.Null, "Opening another map must discard the previous station's pin.");
            pins.Remember(firstGrid, beaconId);
            Assert.That(pins.Read(firstGrid), Is.EqualTo(beaconId));
        });

        await Server.WaitPost(() => ticker.RestartRound());
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var pins = Client.System<Content.Client.Pinpointer.ClientStationMapPinSystem>();
            Assert.That(pins.Read(firstGrid), Is.Null);
            foreach (var uid in new[] { firstGrid, secondGrid, beacon })
            {
                if (CEntMan.EntityExists(uid))
                    CEntMan.DeleteEntity(uid);
            }
        });
    }

    [Test]
    public async Task PackedEngineerCanReadTheirMapAndReachTheLockerRoomPowerPanel()
    {
        await OverrideCVar(Side.Server, CCVars.GameMap, "Packed", sync: false);
        await OverrideCVar(Side.Server, PowerDrillCVars.EngineerPractice, "", sync: false);
        var ticker = Server.System<ServerGameTicker>();
        await Pair.SetJobPriorities((Engineer, JobPriority.High));
        ticker.ToggleReadyAll(true);
        await Server.WaitPost(() => ticker.StartRound());
        await Pair.RunTicksSync(30);
        AssertJob(Pair, Engineer);

        EntityUid player = default, console = default, light = default, backpack = default, mapItem = default;
        Vector2 start = default;
        await Server.WaitAssertion(() =>
        {
            player = ServerSession!.AttachedEntity!.Value;
            var transform = SEntMan.GetComponent<TransformComponent>(player);
            start = transform.LocalPosition;
            Assert.That(start.Y, Is.EqualTo(-31.5f).Within(.1f), "This must be the normal Packed Engineering spawn.");
            var entities = SEntMan.EntityQuery<MetaDataComponent, TransformComponent>()
                .Where(e => e.Item2.GridUid == transform.GridUid).ToArray();
            console = entities.Single(e => e.Item1.EntityName == "Engineering Lockerroom APC").Item1.Owner;
            light = entities.Where(e => SEntMan.TryGetComponent<PoweredLightComponent>(e.Item1.Owner, out var bulb) && bulb.CurrentLit)
                .Select(e => e.Item1.Owner)
                .First(uid => SEntMan.TryGetComponent<ApcPowerReceiverComponent>(uid, out var receiver)
                    && receiver.Provider?.Net is ApcNet { Apcs: [var apc] } && apc.Owner == console);

            var inventory = Server.System<InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(player, "back", out var bag), Is.True);
            backpack = bag!.Value;
            var storage = SEntMan.GetComponent<StorageComponent>(backpack);
            mapItem = storage.StoredItems.Keys.Single(item => SEntMan.HasComponent<StationMapComponent>(item));
        });

        Button backpackButton = null!;
        HotbarGui hotbar = null!;
        var mapNet = SEntMan.GetNetEntity(mapItem);
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            backpackButton = ui.GetActiveUIWidgetOrNull<InventoryGui>()!.BackpackButton;
            hotbar = ui.GetActiveUIWidgetOrNull<HotbarGui>()!;
            Assert.That(hotbar.HeldMapButton.Visible, Is.False, "A map in a bag is not in the active hand.");
        });
        await ClickHudButton(backpackButton);
        await Pair.RunTicksSync(5);
        var interact = Server.System<SharedInteractionSystem>();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<SharedUserInterfaceSystem>().IsUiOpen(backpack, StorageComponent.StorageUiKey.Key), Is.True);
        });
        ItemGridPiece mapPiece = null!;
        await Client.WaitAssertion(() =>
        {
            mapPiece = TestDescendants(hotbar).OfType<ItemGridPiece>()
                .Single(piece => CEntMan.GetNetEntity(piece.Entity) == mapNet);
            Assert.That(ReadTooltip(), Does.Contain("Click to take"));

            var input = Client.ResolveDependency<IInputManager>();
            var function = ContentKeyFunctions.MoveStoredItem;
            try
            {
                foreach (var binding in input.GetKeyBindings(function).ToArray())
                    input.RemoveBinding(binding, markModified: false);
                Assert.That(ReadTooltip(), Does.Contain("Bind Move stored item"));

                var remap = input.RegisterBinding(new KeyBindingRegistration { Function = function, BaseKey = Keyboard.Key.F10 },
                    markModified: false);
                Assert.That(ReadTooltip(), Does.Contain($"{remap.GetKeyString()} to take"));
            }
            finally
            {
                input.ResetBindingsFor(function);
            }

            string? ReadTooltip() => ((Tooltip) mapPiece.TooltipSupplier!(mapPiece)!).Text;
        });
        await ClickHudControl(mapPiece, ContentKeyFunctions.MoveStoredItem);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedHandsSystem>().GetActiveItem(player), Is.EqualTo(mapItem),
                "Click through the real backpack grid, not a server-side pickup."));

        var mapAction = ContentKeyFunctions.UseItemInHand;
        var mapInput = Client.ResolveDependency<IInputManager>();
        try
        {
            string? remappedName = null;
            await Client.WaitAssertion(() =>
            {
                Assert.That(hotbar.HeldMapButton.Visible, Is.True);
                Assert.That(hotbar.HeldMapButton.Text, Is.EqualTo(Loc.GetString("praystation-interaction-open-map")));
                foreach (var binding in mapInput.GetKeyBindings(mapAction).ToArray())
                    mapInput.RemoveBinding(binding, markModified: false);
                remappedName = mapInput.RegisterBinding(
                    new KeyBindingRegistration { Function = mapAction, BaseKey = Keyboard.Key.F10 },
                    markModified: false).GetKeyString();
            });
            await Pair.RunTicksSync(2);
            await Client.WaitAssertion(() =>
            {
                Assert.That(mapInput.GetKeyBinding(mapAction).BaseKey, Is.EqualTo(Keyboard.Key.F10));
                // The headless backend returns an empty key glyph, unlike the graphical client.
                Assert.That(hotbar.HandHintText, Does.Contain(
                    $"{remappedName} · {Loc.GetString("praystation-interaction-open-map")}"));
            });
            await Client.WaitPost(() => mapInput.RemoveBinding(mapInput.GetKeyBinding(mapAction), markModified: false));
            await Pair.RunTicksSync(2);
            await Client.WaitAssertion(() =>
            {
                Assert.That(mapInput.TryGetKeyBinding(mapAction, out _), Is.False);
                Assert.That(hotbar.HandHintText, Does.Not.Contain(Loc.GetString("praystation-interaction-open-map")));
                Assert.That(hotbar.HeldMapButton.Visible, Is.True);
            });

            // Click via the existing use-in-hand interaction while Use held item is unbound.
            await ClickHudButton(hotbar.HeldMapButton);
            await Pair.RunTicksSync(10);
        }
        finally
        {
            await Client.WaitPost(() => mapInput.ResetBindingsFor(mapAction));
        }

        StationMapWindow window = null!;
        Button destination = null!;
        EntityCoordinates destinationPosition = default;
        await Client.WaitAssertion(() =>
        {
            window = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<StationMapWindow>().Single();
            window.FindControl<LineEdit>("FilterBar").SetText("Engineering", invokeEvent: true);
            var room = window.FindControl<BoxContainer>("BeaconButtons").Children.OfType<StationMapBeaconControl>()
                .Single(button => button.Label == Loc.GetString("station-beacon-engineering"));
            Assert.That(room.Visible, Is.True);
            destination = room.FindControl<Button>("MainButton");
            destinationPosition = room.BeaconPosition;
            Assert.That(window.FindControl<NavMapControl>("NavMapScreen").TrackedCoordinates.Count, Is.EqualTo(1),
                "The handheld map should start with its current location marked.");
        });
        await Pair.RunTicksSync(3);
        await ClickHudButton(destination);
        await Client.WaitAssertion(() =>
        {
            var markers = window.FindControl<NavMapControl>("NavMapScreen").TrackedCoordinates;
            Assert.That(markers.ContainsKey(destinationPosition), Is.True, "Clicking Engineering should add the selected room marker.");
            Assert.That(markers.Count, Is.EqualTo(2));
            CheckMapDrawing(Color.Yellow);
            window.Close();
        });

        await ReopenMap();
        Button clear = null!;
        await Client.WaitAssertion(() =>
        {
            var markers = window.FindControl<NavMapControl>("NavMapScreen").TrackedCoordinates;
            Assert.That(markers.ContainsKey(destinationPosition), Is.True, "Reopening must keep Engineering pinned.");
            Assert.That(markers.Count, Is.EqualTo(2), "The current location still needs its separate marker.");
            var distance = window.FindControl<Label>("PinDistance");
            Assert.That(distance.Visible, Is.True);
            var transform = Client.System<SharedTransformSystem>();
            var device = transform.GetWorldPosition(CEntMan.GetEntity(mapNet));
            var target = transform.ToMapCoordinates(destinationPosition).Position;
            var meters = (int) MathF.Ceiling(Vector2.Distance(device, target));
            Assert.That(distance.Text, Is.EqualTo(Loc.GetString("praystation-map-distance", ("meters", meters))));
            clear = window.FindControl<Button>("ClearDestination");
            Assert.That(clear.Disabled, Is.False);
            window.SetSize = window.MinSize;
        });
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() =>
        {
            Assert.That(window.Size.X, Is.LessThanOrEqualTo(510), "Exercise the compact map size.");
            Assert.That(clear.Size.X, Is.GreaterThan(35));
            Assert.That(clear.GlobalPosition.X + clear.Size.X, Is.LessThanOrEqualTo(window.GlobalPosition.X + window.Size.X));
            Assert.That(clear.GlobalPosition.Y + clear.Size.Y, Is.LessThanOrEqualTo(window.GlobalPosition.Y + window.Size.Y));
        });
        await Client.WaitAssertion(() => CheckMapDrawing(Color.Cyan));
        await ClickHudButton(window.FindControl<Button>("CenterDestination"));
        await Client.WaitAssertion(() => CheckMapDrawing(Color.Yellow));
        await ClickHudButton(clear);
        await Client.WaitAssertion(() =>
        {
            Assert.That(clear.Disabled, Is.True);
            Assert.That(window.FindControl<Label>("PinDistance").Visible, Is.False);
            var map = window.FindControl<NavMapControl>("NavMapScreen");
            Assert.That(map.TrackedCoordinates.Count, Is.EqualTo(1));
            using var drawing = new MapDrawingHandle();
            map.DrawMarkersAndLabels(drawing);
            Assert.That(drawing.Circles.Any(c => c.Color == Color.Yellow), Is.False);
            Assert.That(drawing.Circles.Any(c => c.Color == Color.Cyan), Is.True);
            window.Close();
        });

        await ReopenMap();
        NetEntity beaconNet = default;
        await Client.WaitAssertion(() =>
        {
            Assert.That(window.FindControl<NavMapControl>("NavMapScreen").TrackedCoordinates.Count, Is.EqualTo(1),
                "A cleared pin must stay cleared.");
            var room = window.FindControl<BoxContainer>("BeaconButtons").Children.OfType<StationMapBeaconControl>()
                .Single(button => button.Label == Loc.GetString("station-beacon-engineering"));
            destination = room.FindControl<Button>("MainButton");
            var beaconGrid = CEntMan.GetComponent<NavMapComponent>(room.BeaconPosition.EntityId);
            beaconNet = beaconGrid.Beacons.Single(entry => entry.Value.Text == room.Label
                && entry.Value.Position == room.BeaconPosition.Position).Key;
        });
        await ClickHudButton(destination);
        await Server.WaitAssertion(() =>
        {
            var uid = SEntMan.GetEntity(beaconNet);
            Assert.That(SEntMan.HasComponent<NavMapBeaconComponent>(uid), Is.True);
            Server.System<SharedTransformSystem>().Unanchor(uid);
        });
        await Pair.RunTicksSync(35);
        await Client.WaitAssertion(() =>
        {
            Assert.That(window.FindControl<Button>("ClearDestination").Disabled, Is.True,
                "A beacon removed by the server must lose its pin while the map is open.");
            window.Close();
        });
        await ReopenMap();
        await Client.WaitAssertion(() =>
        {
            Assert.That(window.FindControl<NavMapControl>("NavMapScreen").TrackedCoordinates.Count, Is.EqualTo(1));
            window.Close();
        });

        await SendInput(ContentKeyFunctions.Drop, 2);
        await Client.WaitAssertion(() => Assert.That(hotbar.HeldMapButton.Visible, Is.False,
            "The action should go away when the map leaves the active hand."));

        // Movement is normal input from the connected player, never a transform relocation.
        if (MathF.Abs(start.X - 22.5f) > .25f)
            await SendInput(start.X < 22.5f ? EngineKeyFunctions.MoveRight : EngineKeyFunctions.MoveLeft, 7);
        await SendInput(EngineKeyFunctions.MoveUp, 8);
        if (!await CanReachPanel())
            await SendInput(EngineKeyFunctions.MoveUp, 6);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(player).LocalPosition, Is.Not.EqualTo(start));
            Assert.That(interact.InRangeUnobstructed(player, console), Is.True,
                $"Expected to reach the locker room panel from {start}; stopped at {SEntMan.GetComponent<TransformComponent>(player).LocalPosition}.");
            Server.System<ApcSystem>().ApcToggleBreaker(console);
        });
        await Pair.RunTicksSync(8);
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<PoweredLightComponent>(light).CurrentLit, Is.False));
        await SendInput(ContentKeyFunctions.ActivateItemInWorld, 2, SEntMan.GetNetEntity(console));
        await Pair.RunTicksSync(8);
        Button restore = null!;
        await Client.WaitAssertion(() =>
        {
            var panel = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<ApcMenu>().Single();
            Assert.That(panel.Title, Is.EqualTo("Engineering Lockerroom APC"));
            Assert.That(panel.FindControl<RichTextLabel>("DiagnosticNote").GetMessage(),
                Is.EqualTo(Loc.GetString("apc-menu-note-off")));
            restore = panel.FindControl<Button>("BreakerButton");
            Assert.That(restore.Disabled, Is.False);
        });
        await ClickHudButton(restore);
        await Pair.RunTicksSync(15);
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<PoweredLightComponent>(light).CurrentLit, Is.True));
        await Server.WaitPost(() => ticker.RestartRound());

        void CheckMapDrawing(Color centered)
        {
            var map = window.FindControl<NavMapControl>("NavMapScreen");
            using var drawing = new MapDrawingHandle();
            map.DrawMarkersAndLabels(drawing);
            Assert.That(drawing.Labels, Is.Not.Empty);
            Assert.That(drawing.CirclesBeforeLastLabel, Is.Zero, "Room labels must be drawn below the markers.");
            var pin = drawing.Circles.Single(c => c.Color == Color.Yellow);
            var device = drawing.Circles.Single(c => c.Color == Color.Cyan);
            Assert.That(pin.Radius, Is.GreaterThan(device.Radius));
            var focus = centered == Color.Yellow ? pin : device;
            Assert.That(focus.Position.X, Is.EqualTo(map.PixelSize.X / 2f).Within(1));
            Assert.That(focus.Position.Y, Is.InRange(map.PixelSize.Y / 2f - 1, map.PixelSize.Y - focus.Radius));
            Assert.That(map.Size.Y, Is.GreaterThanOrEqualTo(90), "Leave space for the map below the toolbar.");
            Assert.That(map.GlobalPosition.X + map.Size.X, Is.LessThanOrEqualTo(window.GlobalPosition.X + window.Size.X));
            Assert.That(map.GlobalPosition.Y + map.Size.Y, Is.LessThanOrEqualTo(window.GlobalPosition.Y + window.Size.Y));
        }

        async Task ReopenMap()
        {
            await Pair.RunTicksSync(4);
            await ClickHudButton(hotbar.HeldMapButton);
            await Pair.RunTicksSync(10);
            await Client.WaitAssertion(() => window = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot
                .Children.OfType<StationMapWindow>().Single());
        }

        async Task<bool> CanReachPanel()
        {
            var can = false;
            await Server.WaitPost(() => can = interact.InRangeUnobstructed(player, console));
            return can;
        }
    }

    private async Task SendInput(BoundKeyFunction key, int ticks, NetEntity? target = null)
    {
        var input = Client.ResolveDependency<IInputManager>();
        var timing = Client.ResolveDependency<IGameTiming>();
        var session = Client.ResolveDependency<Robust.Client.Player.IPlayerManager>().LocalSession!;
        var system = Client.System<Robust.Client.GameObjects.InputSystem>();
        await Send(BoundKeyState.Down);
        await Pair.RunTicksSync(ticks);
        await Send(BoundKeyState.Up);
        await Pair.RunTicksSync(4);

        async Task Send(BoundKeyState state) => await Client.WaitPost(() =>
        {
            var targetUid = target == null ? EntityUid.Invalid : CEntMan.GetEntity(target.Value);
            var coords = CEntMan.GetComponent<TransformComponent>(
                target == null ? Client.AttachedEntity!.Value : targetUid).Coordinates;
            system.HandleInputCommand(session, key, new ClientFullInputCmdMessage(
                timing.CurTick, timing.TickFraction, input.NetworkBindMap.KeyFunctionID(key))
            {
                State = state,
                Coordinates = coords,
                Uid = targetUid,
            });
        });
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

    private Task ClickHudButton(BaseButton button) => ClickHudControl(button, EngineKeyFunctions.UIClick);

    private async Task ClickHudControl(Control control, BoundKeyFunction function, Control? target = null)
    {
        target ??= control;
        var coords = new ScreenCoordinates(target.GlobalPixelPosition + target.PixelSize / 2,
            control.Window?.Id ?? default);
        var relative = coords.Position / control.UIScale - control.GlobalPosition;
        var relativePixels = coords.Position - control.GlobalPixelPosition;
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await Client.DoGuiEvent(control, new GUIBoundKeyEventArgs(function,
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
