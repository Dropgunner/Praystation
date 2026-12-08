using System.Numerics;
using Robust.Shared.GameObjects;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server.Praystation;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Mobs.Systems;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed partial class PowerDrillTest
{
    [TestCase("corner")]
    [TestCase("alley")] // The fixture is close enough to see if the intervening wall is ignored.
    public async Task SearchRequiresApproachingTheRealSwitch(string room)
    {
        var world = SEntMan.System<BlackoutBoardSystem>();
        var moves = SEntMan.System<BlackoutNavigationSystem>();
        var layout = BlackoutNavigationLayout.Create(room);
        BlackoutBoardSystem.Board board = null!;
        BlackoutBoardSystem.Fault fault = null!;
        await Server.WaitPost(() => board = world.Create(includeVisitor: false, layout: layout));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(world.IsLit(board), Is.True);
            fault = world.Start(board, "blackout-switch");
            var actual = world.Observe(fault);
            var view = JsonSerializer.SerializeToElement(moves.Observe(fault, layout, actual));
            var surroundings = JsonSerializer.SerializeToElement(moves.Describe(fault, layout, actual));
            Assert.That(view.GetProperty("lightOn").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(view.GetProperty("switchOn").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(surroundings.GetProperty("lightSwitch").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(moves.Apply(fault, layout, "move_west", actual), Is.Not.Null);
            Assert.That(moves.Apply(fault, layout, "flip_light_switch", actual), Is.Not.Null);
            Assert.That(world.IsLit(board), Is.False);
        });

        string[] route = room == "corner"
            ? ["move_east", "move_east", "move_south", "move_south"]
            : ["move_east", "move_east", "move_east", "move_south", "move_south", "move_west", "move_west"];
        foreach (var action in route)
        {
            await Server.WaitAssertion(() => Assert.That(moves.Apply(fault, layout, action, world.Observe(fault)), Is.Null));
            await Pair.RunTicksSync(5);
        }
        await Server.WaitAssertion(() =>
        {
            Assert.That(world.IsLit(board), Is.False, "Moving to the switch does not repair it.");
            var surroundings = JsonSerializer.SerializeToElement(moves.Describe(fault, layout, world.Observe(fault)));
            Assert.That(surroundings.GetProperty("lightSwitch").GetProperty("withinReach").GetBoolean(), Is.True);
            Assert.That(moves.Apply(fault, layout, "flip_light_switch", world.Observe(fault)), Is.Null);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(world.IsLit(board), Is.True));
    }

    [Test]
    public async Task PhysicalSearchStepUsesMovementTicksInsteadOfRepositioning()
    {
        var world = SEntMan.System<BlackoutBoardSystem>();
        var moves = SEntMan.System<BlackoutNavigationSystem>();
        var physics = SEntMan.System<BlackoutPhysicalStepSystem>();
        var layout = BlackoutNavigationLayout.Create("corner");
        BlackoutBoardSystem.Board board = null!;
        BlackoutBoardSystem.Fault fault = null!;
        Vector2 start = default;
        await Server.WaitPost(() => board = world.Create(includeVisitor: false, layout: layout));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            fault = world.Start(board, "blackout-switch");
            start = SEntMan.GetComponent<TransformComponent>(board.Engineer).LocalPosition;
            Assert.That(moves.Apply(fault, layout, "move_west", world.Observe(fault), true, out var blocked), Is.Not.Null);
            Assert.That(blocked, Is.False);
            Assert.That(moves.Apply(fault, layout, "move_east", world.Observe(fault), true, out var started), Is.Null);
            Assert.That(started, Is.True);
            Assert.That(SEntMan.GetComponent<TransformComponent>(board.Engineer).LocalPosition, Is.EqualTo(start));
        });

        await Pair.RunTicksSync(6);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<TransformComponent>(board.Engineer).LocalPosition.X, Is.GreaterThan(start.X)));
        await Pair.RunTicksSync(60);
        await Server.WaitAssertion(() =>
        {
            Assert.That(physics.TryConsume(out var reason), Is.True);
            Assert.That(reason, Is.Null);
            var position = SEntMan.GetComponent<TransformComponent>(board.Engineer).LocalPosition;
            Assert.That(MathF.Floor(position.X), Is.EqualTo(MathF.Floor(start.X) + 1));
            Assert.That(MathF.Floor(position.Y), Is.EqualTo(MathF.Floor(start.Y)));
        });
    }

    [Test]
    public async Task SearchRoomProvidesBreathableAirWhileTheObserverConnects()
    {
        var world = SEntMan.System<BlackoutBoardSystem>();
        var moves = SEntMan.System<BlackoutNavigationSystem>();
        var physics = SEntMan.System<BlackoutPhysicalStepSystem>();
        var atmosphere = SEntMan.System<AtmosphereSystem>();
        var mobs = SEntMan.System<MobStateSystem>();
        var layout = BlackoutNavigationLayout.Create("generated-640705");
        BlackoutBoardSystem.Board board = null!;
        await Server.WaitPost(() => board = world.Create(includeVisitor: false, layout: layout));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var air = atmosphere.GetTileMixture(board.Engineer);
            Assert.That(air, Is.Not.Null);
            Assert.That(air!.Pressure, Is.InRange(85f, 115f));
            Assert.That(air.GetMoles(Gas.Oxygen), Is.GreaterThan(19f));
            Assert.That(air.Immutable, Is.False, "Check the actual grid mixture, not the ambient map fallback.");
        });

        await Pair.RunSeconds(48);
        await Server.WaitAssertion(() =>
        {
            Assert.That(mobs.IsAlive(board.Engineer), Is.True);
            var fault = world.Start(board, "blackout-switch");
            Assert.That(moves.Apply(fault, layout, "move_south", world.Observe(fault), true, out var started), Is.Null);
            Assert.That(started, Is.True);
        });
        await Pair.RunTicksSync(80);
        await Server.WaitAssertion(() =>
        {
            Assert.That(physics.TryConsume(out var reason), Is.True);
            Assert.That(reason, Is.Null);
        });
    }

    [Test]
    public async Task SearchFixtureConditionReflectsRealTubeRatherThanTheFaultLabel()
    {
        var world = SEntMan.System<BlackoutBoardSystem>();
        var moves = SEntMan.System<BlackoutNavigationSystem>();
        var layout = BlackoutNavigationLayout.Create("corner");
        BlackoutBoardSystem.Board board = null!;
        BlackoutBoardSystem.Fault fault = null!;
        await Server.WaitPost(() => board = world.Create(includeVisitor: false, layout: layout));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            fault = world.Start(board, "blackout-switch");
            Assert.That(moves.Catalog(fault), Does.Contain("eject_bulb"));
            Assert.That(JsonSerializer.SerializeToElement(moves.Observe(fault, layout, world.Observe(fault)))
                .GetProperty("installedBulb").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(moves.Apply(fault, layout, "eject_bulb", world.Observe(fault)), Is.Not.Null);
        });
        foreach (var action in new[] { "move_east", "move_east", "move_south", "move_south" })
        {
            await Server.WaitAssertion(() =>
                Assert.That(moves.Apply(fault, layout, action, world.Observe(fault)), Is.Null));
            await Pair.RunTicksSync(5);
        }

        await Server.WaitAssertion(() =>
        {
            string? Condition() => JsonSerializer.SerializeToElement(moves.Observe(fault, layout, world.Observe(fault)))
                .GetProperty("installedBulb").GetString();
            Assert.That(Condition(), Is.EqualTo("working"), "An off switch does not imply a broken tube.");
            Assert.That(moves.Apply(fault, layout, "eject_bulb", world.Observe(fault)), Is.Null);
            Assert.That(Condition(), Is.EqualTo("empty"));
            Assert.That(world.IsLit(board), Is.False);
        });
    }

    [Test]
    public async Task SearchHandoffRequiresFindingTheAssistantAndRestoringTheBreaker()
    {
        var world = SEntMan.System<BlackoutBoardSystem>();
        var moves = SEntMan.System<BlackoutNavigationSystem>();
        var layout = BlackoutNavigationLayout.Create("corner");
        BlackoutBoardSystem.Board board = null!;
        BlackoutBoardSystem.Fault fault = null!;
        await Server.WaitPost(() => board = world.Create(includeVisitor: false, layout: layout));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var start = SEntMan.GetComponent<TransformComponent>(board.Engineer).LocalPosition;
            fault = world.Start(board, "blackout-basic", layout);
            Assert.That(SEntMan.GetComponent<TransformComponent>(board.Engineer).LocalPosition, Is.EqualTo(start));
            var status = world.Observe(fault);
            Assert.That(status.Bulb, Is.EqualTo("assistant"));
            Assert.That(status.LightOn, Is.False);
            Assert.That(JsonSerializer.SerializeToElement(moves.Describe(fault, layout, status))
                .GetProperty("assistant").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(moves.Apply(fault, layout, "ask_assistant", status), Is.Not.Null);
        });

        string[] actions = ["move_east", "move_east", "move_south", "move_south",
            "ask_assistant", "pick_up_bulb", "install_bulb", "reset_breaker"];
        for (var i = 0; i < actions.Length; i++)
        {
            var action = actions[i];
            var last = i == actions.Length - 1;
            await Server.WaitAssertion(() => Assert.That(moves.Apply(fault, layout, action, world.Observe(fault)), Is.Null, action));
            await Pair.RunTicksSync(5);
            await Server.WaitAssertion(() => Assert.That(world.IsLit(board), Is.EqualTo(last), action));
        }
    }
}
