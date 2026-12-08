using System.Linq;
using System.Numerics;
using Content.Shared.Interaction;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Server.Praystation;

/// <summary>Bounded tile-step interaction adapter for the disposable live lab only.</summary>
public sealed partial class BlackoutNavigationSystem : EntitySystem
{
    public const string Scenario = "blackout-search";
    public const string CompoundScenario = "blackout-search-compound";

    public const string HandoffScenario = "blackout-search-handoff";

    public static bool IsSearch(string scenario) => scenario is Scenario or CompoundScenario or HandoffScenario;

    private static readonly (string Action, string Direction, Vector2i Delta)[] Directions =
    [
        ("move_north", "north", new(0, 1)),
        ("move_east", "east", new(1, 0)),
        ("move_south", "south", new(0, -1)),
        ("move_west", "west", new(-1, 0)),
    ];

    [Dependency] private BlackoutBoardSystem _boards = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private BlackoutPhysicalStepSystem _physical = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;

    public string[] Catalog(BlackoutBoardSystem.Fault fault)
    {
        string[] actions = ["pick_up_bulb", "install_bulb", "eject_bulb", "reset_breaker", "flip_light_switch",
            "wait", .. Directions.Select(direction => direction.Action)];
        return fault.Assistant.HasValue ? [..actions, "ask_assistant"] : actions;
    }

    private Vector2i Position(BlackoutBoardSystem.Board board)
    {
        var local = Transform(board.Engineer).LocalPosition;
        return new((int) MathF.Floor(local.X), (int) MathF.Floor(local.Y));
    }

    private bool Visible(EntityUid engineer, EntityUid target) =>
        _interaction.InRangeUnobstructed(engineer, target, range: 2.25f);

    public object Observe(BlackoutBoardSystem.Fault fault, BlackoutNavigationLayout layout,
        BlackoutBoardSystem.Observation actual)
    {
        var engineer = fault.Board.Engineer;
        var position = Position(fault.Board) - layout.Start;
        var fixtureVisible = Visible(engineer, fault.Board.Fixture);
        var switchVisible = fault.LightSwitch is { } lightSwitch && Visible(engineer, lightSwitch);
        return new
        {
            position = new { x = position.X, y = position.Y },
            lightOn = fixtureVisible ? actual.LightOn : (bool?) null,
            switchOn = switchVisible ? actual.SwitchOn : null,
            installedBulb = fixtureVisible ? _boards.FixtureCondition(fault.Board) : null,
            hands = actual.Bulb == "hand" ? "holding bulb" : "not holding spare bulb",
        };
    }

    public object Describe(BlackoutBoardSystem.Fault fault, BlackoutNavigationLayout layout,
        BlackoutBoardSystem.Observation actual)
    {
        var engineer = fault.Board.Engineer;
        var fixture = fault.Board.Fixture;
        var position = Position(fault.Board);
        var fixtureVisible = Visible(engineer, fixture);
        var target = layout.Fixture - position;
        var switchVisible = fault.LightSwitch is { } lightSwitch && Visible(engineer, lightSwitch);
        var scene = new
        {
            adjacentTiles = Directions.ToDictionary(step => step.Direction,
                step => layout.CanStand(position + step.Delta) ? "floor" : "blocked"),
            lightFixture = fixtureVisible
                ? new { offset = new { x = target.X, y = target.Y }, lit = actual.LightOn,
                    withinReach = _interaction.InRangeUnobstructed(engineer, fixture) }
                : null,
            lightSwitch = switchVisible
                ? new { offset = new { x = target.X, y = target.Y }, on = actual.SwitchOn,
                    withinReach = _interaction.InRangeUnobstructed(engineer, fault.LightSwitch!.Value) }
                : null,
            looseBulb = actual.Bulb == "floor" && Visible(engineer, fault.Bulb)
                ? new { withinReach = _interaction.InRangeUnobstructed(engineer, fault.Bulb) }
                : null,
            breaker = Visible(engineer, fault.Board.Breaker)
                ? new { on = actual.BreakerOn, withinReach = _interaction.InRangeUnobstructed(engineer, fault.Board.Breaker) }
                : null,
        };
        if (fault.Assistant is not { } assistant)
            return scene;

        return new
        {
            scene.adjacentTiles, scene.lightFixture, scene.lightSwitch, scene.looseBulb, scene.breaker,
            assistant = Visible(engineer, assistant)
                ? new { holdingBulb = actual.Bulb == "assistant",
                    withinReach = _interaction.InRangeUnobstructed(engineer, assistant) }
                : null,
        };
    }

    public string? Apply(BlackoutBoardSystem.Fault fault, BlackoutNavigationLayout layout, string action,
        BlackoutBoardSystem.Observation actual) => Apply(fault, layout, action, actual, false, out _);

    public string? Apply(BlackoutBoardSystem.Fault fault, BlackoutNavigationLayout layout, string action,
        BlackoutBoardSystem.Observation actual, bool physical, out bool startedPhysical)
    {
        startedPhysical = false;
        var engineer = fault.Board.Engineer;
        foreach (var direction in Directions)
        {
            if (action != direction.Action)
                continue;
            var nextCell = Position(fault.Board) + direction.Delta;
            if (Transform(engineer).ParentUid != fault.Board.Grid || !layout.CanStand(nextCell))
                return "The adjacent tile is blocked.";
            if (physical)
            {
                startedPhysical = _physical.TryStart(engineer, fault.Board.Grid, nextCell, direction.Delta);
                return startedPhysical ? null : "The private lab actor could not start a physical step.";
            }
            _transform.SetCoordinates(engineer,
                new EntityCoordinates(fault.Board.Grid, new Vector2(nextCell.X + 0.5f, nextCell.Y + 0.5f)));
            return null;
        }

        if (action == "wait")
            return null;

        EntityUid? targetEntity = action switch
        {
            "ask_assistant" => fault.Assistant,
            "pick_up_bulb" when actual.Bulb == "floor" => fault.Bulb,
            "install_bulb" or BlackoutBoardSystem.EjectBulb => fault.Board.Fixture,
            "reset_breaker" => fault.Board.Breaker,
            BlackoutBoardSystem.FlipSwitch => fault.LightSwitch,
            _ => null,
        };
        if (targetEntity is not { } target || !_interaction.InRangeUnobstructed(engineer, target))
            return "There is no matching object within reach.";
        // This action is in the search catalog regardless of fault; operate the
        // physical fixture, rather than gating it on the hidden fault label.
        return action == BlackoutBoardSystem.EjectBulb
            ? _boards.EjectFixtureBulb(fault.Board)
            : _boards.Apply(fault, action, actual);
    }
}
