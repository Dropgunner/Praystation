using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.Containers;

namespace Content.Client.Light.EntitySystems;

/// <summary>
/// Read-only suggestions for the existing primary interaction. This never performs the action.
/// The caller provides the current, in-range world target.
/// </summary>
public sealed partial class LightInteractionHintSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedPoweredLightSystem _lights = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;

    public LightInteractionHint GetHint(Entity<HandsComponent> player, EntityUid target)
    {
        if (Deleted(target) || player.Comp.ActiveHandId is not { } hand)
            return LightInteractionHint.None;

        var held = _hands.GetActiveItem(player.AsNullable());
        var pickup = held == null
            && HasComp<LightBulbComponent>(target)
            && !_containers.IsEntityInContainer(target);
        var install = held is { } bulb
            && TryComp<PoweredLightComponent>(target, out var light)
            && _lights.CanFitBulb((target, light), bulb);

        if ((!pickup && !install) || _combat.IsInCombatMode(player)
            || !_blocker.CanInteract(player, target) || !_blocker.CanComplexInteract(player)
            || !_interaction.IsAccessible(player.Owner, target))
            return LightInteractionHint.None;

        if (_interaction.TryGetUsedEntity(player, out var used) ? used != held : held != null)
            return LightInteractionHint.None;

        if (pickup)
            return _hands.CanPickupToHand(player, target, hand, handsComp: player.Comp)
                ? LightInteractionHint.PickUp
                : LightInteractionHint.None;

        return LightInteractionHint.Install;
    }
}

public enum LightInteractionHint : byte
{
    None,
    PickUp,
    Install,
}
