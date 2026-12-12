using Content.Client.Light.EntitySystems;
using Content.Client.Outline;
using Content.Client.UserInterface.Systems.Hotbar.Widgets;
using Content.Shared.Hands.Components;
using Content.Shared.Pinpointer;
using Content.Shared.Input;

using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Localization;

namespace Content.Client.UserInterface.Systems.Hands;

public sealed partial class HandsUIController
{
    [Dependency] private IInputManager _input = default!;
    [UISystemDependency] private readonly InteractionOutlineSystem _outline = default!;
    [UISystemDependency] private readonly LightInteractionHintSystem _lightHint = default!;

    internal void OpenHeldMap()
    {
        if (_handsSystem.TryGetPlayerHands(out var player)
            && player.Value.Comp.ActiveHandId is { } handId
            && _entities.HasComponent<StationMapComponent>(_handsSystem.GetActiveItem(player.Value.AsNullable())))
        {
            _handsSystem.UIHandClick(player.Value, handId);
        }
    }

    private void UpdateHandHint(HotbarGui gui)
    {
        if (!_handsSystem.TryGetPlayerHands(out var player)
            || player.Value.Comp.ActiveHandId is not { } handId
            || !_handsSystem.TryGetHand(player.Value.AsNullable(), handId, out var hand))
        {
            gui.HeldMapButton.Visible = false;
            gui.SetHandHint(null);
            return;
        }

        var side = Loc.GetString(hand.Value.Location switch
        {
            HandLocation.Left => "praystation-hand-left",
            HandLocation.Right => "praystation-hand-right",
            _ => "praystation-hand-middle",
        });
        var held = _handsSystem.GetActiveItem(player.Value.AsNullable());
        var holdingMap = _entities.HasComponent<StationMapComponent>(held);
        gui.HeldMapButton.Visible = holdingMap;
        var status = _entities.TryGetComponent(held, out MetaDataComponent? metadata)
            ? metadata.EntityName
            : Loc.GetString("praystation-hand-empty");

        var handText = Loc.GetString("praystation-active-hand", ("side", side), ("item", status));
        if (_outline.HoveredWorldTargetOutOfReach)
        {
            gui.SetHandHint(Loc.GetString("praystation-hand-and-reach", ("hand", handText)));
            return;
        }

        if (_outline.InRangeWorldTarget is not { } target ||
            !_input.TryGetKeyBinding(EngineKeyFunctions.Use, out var binding))
        {
            ShowHeldItemHint();
            return;
        }

        var hint = _lightHint.GetHint(player.Value, target);
        if (hint == LightInteractionHint.None)
        {
            ShowHeldItemHint();
            return;
        }

        // Describe the stock binding as "Click" but honor custom primary interaction bindings.
        var key = binding.BaseKey == Keyboard.Key.MouseLeft
            && binding.Mod1 == Keyboard.Key.Unknown
            && binding.Mod2 == Keyboard.Key.Unknown
            && binding.Mod3 == Keyboard.Key.Unknown
                ? Loc.GetString("praystation-interaction-click")
                : binding.GetKeyString();
        var action = Loc.GetString(hint == LightInteractionHint.PickUp
            ? "praystation-interaction-pick-up-bulb"
            : "praystation-interaction-install-bulb");
        gui.SetHandHint(Loc.GetString("praystation-hand-and-action",
            ("hand", handText), ("key", key), ("action", action)));

        void ShowHeldItemHint()
        {
            if (holdingMap &&
                _input.TryGetKeyBinding(ContentKeyFunctions.UseItemInHand, out var useBinding))
            {
                gui.SetHandHint(Loc.GetString("praystation-hand-and-action", ("hand", handText),
                    ("key", useBinding.GetKeyString()), ("action", Loc.GetString("praystation-interaction-open-map"))));
                return;
            }

            gui.SetHandHint(handText);
        }
    }
}
