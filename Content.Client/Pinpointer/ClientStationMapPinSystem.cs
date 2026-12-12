using Content.Shared.GameTicking;
using Content.Shared.Pinpointer;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Client.Pinpointer;

/// <summary>Keeps one private map pin for the current player and station. Nothing is sent to the server.</summary>
public sealed partial class ClientStationMapPinSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;

    private record struct Scope(EntityUid Player, EntityUid? PlayerGrid, MapId PlayerMap, EntityUid Grid, MapId GridMap);
    private (Scope Scope, NetEntity Beacon)? _pin;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(_ => _pin = null);
        SubscribeNetworkEvent<RoundRestartCleanupEvent>(_ => _pin = null);
    }

    private Scope? GetScope(EntityUid grid)
    {
        if (_player.LocalEntity is not { } player ||
            !TryComp(player, out TransformComponent? viewer) ||
            !TryComp(grid, out TransformComponent? mapped))
            return null;

        return new Scope(player, viewer.GridUid, viewer.MapID, grid, mapped.MapID);
    }

    public override void Update(float frameTime)
    {
        if (_pin is { } pin && (GetScope(pin.Scope.Grid) != pin.Scope ||
            (TryComp<NavMapComponent>(pin.Scope.Grid, out var nav) && !nav.Beacons.ContainsKey(pin.Beacon))))
            _pin = null;
    }

    internal NetEntity? Read(EntityUid? grid, bool opening = false)
    {
        if (_pin is not { } pin)
            return null;

        if (grid is not { } target || GetScope(target) != pin.Scope)
        {
            // An old window must never discard the new window's destination during its frame refresh.
            if (opening)
                _pin = null;
            return null;
        }

        return pin.Beacon;
    }

    internal void Remember(EntityUid grid, NetEntity? beacon)
    {
        if (beacon is { } id && GetScope(grid) is { } scope &&
            TryComp<NavMapComponent>(grid, out var nav) && nav.Beacons.ContainsKey(id))
            _pin = (scope, id);
        else if (_pin is { } pin && pin.Scope.Grid == grid)
            _pin = null;
    }
}
