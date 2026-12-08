using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Physics.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.Praystation;

/// <summary>One opt-in lab actor's bounded cardinal input. Never repositions or controls a player.</summary>
public sealed partial class BlackoutPhysicalStepSystem : EntitySystem
{
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(2);
    [Dependency] private AtmosphereSystem _air = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedMoverController _mover = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;

    private Motion? _motion;
    private bool _ready;
    private string? _failure;
    private sealed record Motion(EntityUid Actor, EntityUid Grid, Direction Direction, Vector2 Axis,
        Vector2i Cell, Vector2 Start, Vector2 Center, TimeSpan Deadline);

    public bool TryStart(EntityUid actor, EntityUid grid, Vector2i target, Vector2i direction)
    {
        if (_motion != null || _ready || HasComp<ActorComponent>(actor)
            || !TryComp<InputMoverComponent>(actor, out var input) || Transform(actor).ParentUid != grid)
            return false;

        var local = Transform(actor).LocalPosition;
        var cell = new Vector2i((int) MathF.Floor(local.X), (int) MathF.Floor(local.Y));
        if (target != cell + direction)
            return false;

        var cardinal = (direction.X, direction.Y) switch
        {
            (1, 0) => Direction.East,
            (-1, 0) => Direction.West,
            (0, 1) => Direction.North,
            (0, -1) => Direction.South,
            _ => Direction.Invalid,
        };
        if (cardinal == Direction.Invalid)
            return false;
        _motion = new(actor, grid, cardinal, new Vector2(direction.X, direction.Y), target, local,
            new Vector2(target.X + 0.5f, target.Y + 0.5f), _timing.CurTime + StepTimeout);
        _mover.SetVelocityDirection((actor, input), cardinal, 0, true);
        return true;
    }

    public override void Update(float frameTime)
    {
        if (_motion is not { } motion)
            return;
        // Don't touch input or velocity if this lab entity somehow becomes a player.
        if (HasComp<ActorComponent>(motion.Actor)
            || !TryComp<TransformComponent>(motion.Actor, out var transform) || transform.ParentUid != motion.Grid)
        {
            Stop();
            _failure = "The lab actor is no longer available for a physical step.";
            _ready = true;
            return;
        }

        var current = transform.LocalPosition;
        var remaining = Vector2.Dot(motion.Center - current, motion.Axis);
        if (remaining > 0.15f && _timing.CurTime < motion.Deadline)
            return;
        var cell = new Vector2i((int) MathF.Floor(current.X), (int) MathF.Floor(current.Y));
        _failure = cell == motion.Cell ? null : "Physical movement did not reach the adjacent tile.";
        Log.Info($"Lab step {motion.Direction} to {motion.Cell}: started {motion.Start}, "
                 + $"ended {current}, center {motion.Center}, remaining {remaining:F3}, "
                 + $"accepted {_failure == null}, at deadline {_timing.CurTime >= motion.Deadline}.");
        if (_failure != null)
        {
            TryComp<InputMoverComponent>(motion.Actor, out var input);
            TryComp<PhysicsComponent>(motion.Actor, out var body);
            var gas = _air.GetTileMixture(motion.Actor);
            Log.Info($"Lab step stall: alive {_mobs.IsAlive(motion.Actor)}, critical {_mobs.IsCritical(motion.Actor)}, "
                     + $"canMove {input?.CanMove}, held {input?.HeldMoveButtons}, wish {input?.WishDir}, "
                     + $"relativeAngle {input?.RelativeRotation}, body {body?.BodyStatus}, awake {body?.Awake}, "
                     + $"velocity {body?.LinearVelocity}, pressure {gas?.Pressure:F1} kPa, oxygen {gas?.GetMoles(Gas.Oxygen):F1} mol.");
        }
        Stop();
        _ready = true;
    }

    public bool TryConsume(out string? failure)
    {
        failure = _failure;
        if (!_ready)
            return false;
        _ready = false;
        _failure = null;
        return true;
    }

    public void Cancel()
    {
        Stop();
        _ready = false;
        _failure = null;
    }

    private void Stop()
    {
        if (_motion is not { } motion)
            return;
        _motion = null;
        if (HasComp<ActorComponent>(motion.Actor))
            return;
        if (TryComp<InputMoverComponent>(motion.Actor, out var input))
            _mover.SetVelocityDirection((motion.Actor, input), motion.Direction, 0, false);
        if (Exists(motion.Actor))
            _physics.SetLinearVelocity(motion.Actor, Vector2.Zero);
    }
}
