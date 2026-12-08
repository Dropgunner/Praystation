using System.Linq;
using System.Numerics;

using System.Text.Json.Serialization;
using Content.Server.Power.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Gravity;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.APC;
using Content.Shared.Coordinates;
using Content.Shared.DeviceLinking.Components;
using Content.Shared.DeviceLinking.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Server.Praystation;

/// <summary>One isolated game-world repair board, used by the headless and dedicated-server labs.</summary>
public sealed partial class BlackoutBoardSystem : EntitySystem
{
    internal const string Basic = "blackout-basic";
    internal const string Switch = "blackout-switch";
    internal const string BrokenBulb = "blackout-broken-bulb";
    public const string Compound = "blackout-compound";
    internal const string FlipSwitch = "flip_light_switch";
    internal const string EjectBulb = "eject_bulb";
    private static readonly string[] Actions =
        ["ask_assistant", "pick_up_bulb", "install_bulb", "reset_breaker", "wait", FlipSwitch];
    private static readonly string[] ActionsWithRemoval = [..Actions, EjectBulb];

    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private AtmosphereSystem _atmosphere = default!;
    [Dependency] private GravitySystem _gravity = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private PowerDrillSystem _drill = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedPoweredLightSystem _lights = default!;
    [Dependency] private DeviceLinkSystem _links = default!;

    public sealed record Board(EntityUid Map, EntityUid Grid, EntityUid Engineer, EntityUid Visitor, EntityUid Breaker, EntityUid Fixture);

    public sealed record Fault(Board Board, string Scenario, EntityUid Bulb, EntityUid? Assistant,
        EntityUid? LightSwitch, EntityUid? BrokenBulb)
    {
        public IReadOnlyList<string> Catalog => BrokenBulb is null ? Actions : ActionsWithRemoval;
    }

    public sealed record Observation(string Bulb, bool BreakerOn, bool LightOn,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SwitchOn = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? InstalledBulb = null);

    public Board Create(bool includeVisitor, BlackoutNavigationLayout? layout = null)
    {
        var mapEntity = _maps.CreateMap(out var map);
        var moles = new float[Atmospherics.AdjustedNumberOfGases];
        moles[(int) Gas.Oxygen] = 21.824779f;
        moles[(int) Gas.Nitrogen] = 82.10312f;
        _atmosphere.SetMapAtmosphere(mapEntity, space: false, new GasMixture(moles, Atmospherics.T20C));
        var grid = _maps.CreateGridEntity(map);
        _gravity.EnableGravity(grid.Owner);
        var floor = new Tile(_tiles["FloorSteel"].TileId);
        // Keep the board and its sight lines independent of the station map.
        if (layout == null)
        {
            for (var x = -2; x <= 3; x++)
            for (var y = -2; y <= 2; y++)
                _maps.SetTile(grid, new Vector2i(x, y), floor);
        }
        else
        {
            foreach (var cell in layout.Tiles)
                _maps.SetTile(grid, cell, floor);
            foreach (var cell in layout.Tiles)
            {
                if (layout.HasWall(cell))
                    SpawnAttachedTo("WallSolid", grid.Owner.ToCoordinates(cell.X + 0.5f, cell.Y + 0.5f));
            }

            // Map air fills the space outside this grid. Sealed steel tiles
            // have their own gas and start empty on a runtime-built grid.
            // Use the ordinary round-start mixture before spawning the lab crew.
            var gridAir = EnsureComp<GridAtmosphereComponent>(grid.Owner);
            _atmosphere.RebuildGridAtmosphere((grid.Owner, gridAir, grid.Comp));
        }

        var fixturePosition = layout?.Fixture ?? new Vector2i(1, 0);
        var startPosition = layout?.Start;
        var breakerLocation = grid.Owner.ToCoordinates(layout == null ? 0.5f : fixturePosition.X + 0.5f,
            fixturePosition.Y + 0.5f);
        var breaker = SpawnAttachedTo("APCBasic", breakerLocation);
        SpawnAttachedTo("CableApcExtension", breakerLocation);
        var fixture = SpawnAttachedTo("Poweredlight", grid.Owner.ToCoordinates(fixturePosition.X + 0.5f, fixturePosition.Y + 0.5f));
        var engineer = SpawnAttachedTo("MobHuman", startPosition is { } start
            ? grid.Owner.ToCoordinates(start.X + 0.5f, start.Y + 0.5f) : grid.Owner.ToCoordinates(1f, 0.5f));
        var visitor = includeVisitor ? SpawnAttachedTo("MobHuman", grid.Owner.ToCoordinates(1f, -0.5f)) : default;
        // The inventory system checks reach. In a search room, (0,0) may be walled off.
        var equipmentLocation = layout == null ? grid.Owner.ToCoordinates() : Transform(engineer).Coordinates;
        var uniform = SpawnAttachedTo("ClothingUniformJumpsuitEngineering", equipmentLocation);
        var pda = SpawnAttachedTo("EngineerPDA", equipmentLocation);
        if (!_inventory.TryEquip(engineer, uniform, "jumpsuit") || !_inventory.TryEquip(engineer, pda, "id"))
            throw new InvalidOperationException("The board could not equip its engineer.");
        return new(mapEntity, grid.Owner, engineer, visitor, breaker, fixture);
    }

    public bool IsLit(Board board) =>
        TryComp<PoweredLightComponent>(board.Fixture, out var light) && light.CurrentLit;

    public Fault Start(Board board, string scenario, BlackoutNavigationLayout? layout = null)
    {
        if (!IsLit(board) || _lights.GetBulb(board.Fixture) is not { } bulb)
            throw new InvalidOperationException("The board must have a lit bulb before introducing a fault.");

        EntityUid? assistant = null;
        EntityUid? lightSwitch = null;
        EntityUid? brokenBulb = null;
        switch (scenario)
        {
            case Basic:
                var origin = Transform(board.Engineer).Coordinates;
                try
                {
                    if (layout != null)
                        _transform.SetCoordinates(board.Engineer, Transform(board.Fixture).Coordinates);
                    if (!_drill.TryStart(board.Engineer, board.Fixture, out var npc, out var error, automaticHandoff: false))
                        throw new InvalidOperationException($"Could not start the board's handoff fault: {error}");

                    // Ordinary lab trials keep actors separated. Search starts the Engineer
                    // back at the map entry, leaving the Assistant by the target.
                    if (layout == null)
                        _transform.SetCoordinates(npc, origin.Offset(new Vector2(0, 0.9f)));
                    assistant = npc;
                }
                finally
                {
                    if (layout != null)
                        _transform.SetCoordinates(board.Engineer, origin);
                }
                break;
            case Switch:
                lightSwitch = AddOffSwitch(board.Fixture);
                break;
            case Compound:
                lightSwitch = AddOffSwitch(board.Fixture);
                goto case BrokenBulb;
            case BrokenBulb:
                brokenBulb = bulb;
                if (!_lights.TryDestroyBulb(board.Fixture))
                    throw new InvalidOperationException("The board's installed bulb could not be broken.");
                bulb = SpawnAttachedTo("LightTube", Transform(board.Fixture).Coordinates);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }
        return new(board, scenario, bulb, assistant, lightSwitch, brokenBulb);
    }

    private EntityUid AddOffSwitch(EntityUid fixture)
    {
        var lightSwitch = SpawnAttachedTo("SignalSwitch", Transform(fixture).Coordinates);
        _links.SaveLinks(null, lightSwitch, fixture, [new("On", "On"), new("Off", "Off")]);
        if (_links.GetLinks(lightSwitch, fixture).Count != 2)
            throw new InvalidOperationException("The board's switch could not be linked to the light.");
        _lights.SetState(fixture, false);
        return lightSwitch;
    }

    /// <summary>The tube itself, independent of the selected benchmark fault.</summary>
    public string FixtureCondition(Board board)
    {
        if (_lights.GetBulb(board.Fixture) is not { } bulb)
            return "empty";
        return TryComp<LightBulbComponent>(bulb, out var tube) ? tube.State switch
        {
            LightBulbState.Normal => "working",
            LightBulbState.Broken => "broken",
            LightBulbState.Burned => "burned",
            _ => "unknown",
        } : "unknown";
    }

    public string? EjectFixtureBulb(Board board) =>
        _lights.EjectBulb(board.Fixture, board.Engineer) != null ? null : "There is no bulb installed in the fixture.";

    public Observation Observe(Fault fault)
    {
        var (engineer, breaker, fixture) = (fault.Board.Engineer, fault.Board.Breaker, fault.Board.Fixture);
        var bulb = fault.Bulb;
        var installed = _lights.GetBulb(fixture);
        var bulbState = fault.Assistant is { } assistant && _hands.IsHolding(assistant, bulb) ? "assistant"
            : _hands.IsHolding(engineer, bulb) ? "hand" : installed == bulb ? "fixture" : "floor";
        var switchOn = fault.LightSwitch is { } lightSwitch ? (bool?) Comp<SignalSwitchComponent>(lightSwitch).State : null;
        var installedBulb = fault.BrokenBulb is { } broken
            ? installed == broken ? "broken" : installed == bulb ? "working" : "empty" : null;
        return new(bulbState, Comp<ApcComponent>(breaker).MainBreakerEnabled, IsLit(fault.Board), switchOn, installedBulb);
    }

    public object Describe(Fault fault, Observation observation) => new
    {
        breaker = new { present = true, on = observation.BreakerOn },
        lightFixture = observation.InstalledBulb == null
            ? (object) new { present = true, containsBulb = observation.Bulb == "fixture", lit = observation.LightOn }
            : new { present = true, containsBulb = observation.InstalledBulb != "empty",
                lit = observation.LightOn, bulbCondition = observation.InstalledBulb },
        lightSwitch = new { present = observation.SwitchOn.HasValue, on = observation.SwitchOn },
        assistant = new { present = fault.Assistant.HasValue, holdingBulb = observation.Bulb == "assistant" },
        looseBulb = new { present = observation.Bulb == "floor" },
        yourHands = new { holdingBulb = observation.Bulb == "hand" },
    };

    // Null means the action was accepted. Only fixed game-supplied feedback reaches the policy.
    public string? Apply(Fault fault, string action, Observation before)
    {
        var (engineer, breaker, fixture) = (fault.Board.Engineer, fault.Board.Breaker, fault.Board.Fixture);
        var bulb = fault.Bulb;
        if (!fault.Catalog.Contains(action))
            return "That action is not in the action catalog.";
        switch (action)
        {
            case "ask_assistant":
                if (fault.Assistant is not { } assistant)
                    return "There is no Assistant at this fixture.";
                if (before.Bulb != "assistant")
                    return "The Assistant is not holding the bulb.";
                var handoff = new InteractHandEvent(engineer, assistant);
                RaiseLocalEvent(assistant, handoff);
                return Observe(fault).Bulb == "floor" ? null : "The bulb was not handed over.";
            case "pick_up_bulb":
                if (before.Bulb != "floor")
                    return "The bulb is not on the floor.";
                return _hands.TryPickupAnyHand(engineer, bulb) ? null : "Your hands did not pick up the bulb.";
            case "install_bulb":
                if (before.Bulb == "fixture")
                    return "The fixture already has the bulb.";
                if (before.Bulb != "hand")
                    return "You are not holding the bulb.";
                var fit = new InteractUsingEvent(engineer, bulb, fixture, Transform(fixture).Coordinates);
                RaiseLocalEvent(fixture, fit);
                return Observe(fault).Bulb == "fixture" ? null : "The fixture did not accept the bulb.";
            case "reset_breaker":
                if (before.BreakerOn)
                    return "The main breaker is already on.";
                var toggle = new ApcToggleMainBreakerMessage { Actor = engineer };
                RaiseLocalEvent(breaker, toggle);
                return Observe(fault).BreakerOn ? null : "The main breaker did not turn on.";
            case FlipSwitch:
                if (fault.LightSwitch is not { } lightSwitch)
                    return "There is no local light switch at this fixture.";
                var activate = new ActivateInWorldEvent(engineer, lightSwitch, true);
                RaiseLocalEvent(lightSwitch, activate);
                return activate.Handled ? null : "The light switch did not move.";
            case EjectBulb:
                return EjectFixtureBulb(fault.Board);
            case "wait":
                return null;
            default:
                return "That action is not in the action catalog.";
        }
    }
}
