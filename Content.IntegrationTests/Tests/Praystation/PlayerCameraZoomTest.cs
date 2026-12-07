using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Client.Viewport;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Input;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed class PlayerCameraZoomTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task LivingPlayerCanZoomBothWaysAndReset()
    {
        await Client.WaitAssertion(() =>
        {
            Assert.That(InputManager.GetKeyBindings(ContentKeyFunctions.ZoomIn)
                .Select(binding => binding.BaseKey), Does.Contain(Keyboard.Key.Equal).And.Contain(Keyboard.Key.NumpadNum6));
            Assert.That(InputManager.GetKeyBindings(ContentKeyFunctions.ZoomOut)
                .Select(binding => binding.BaseKey), Does.Contain(Keyboard.Key.Minus).And.Contain(Keyboard.Key.NumpadNum4));
            Assert.That(InputManager.GetKeyBindings(ContentKeyFunctions.ResetZoom)
                .Any(binding => binding.BaseKey == Keyboard.Key.Num0 && binding.Mod1 == Keyboard.Key.Control), Is.True);
        });

        await Check(Vector2.One);
        await PressKey(ContentKeyFunctions.ZoomOut);
        await Check(new Vector2(1.2f));
        await PressKey(ContentKeyFunctions.ZoomOut);
        await Check(new Vector2(1.2f));
        await PressKey(ContentKeyFunctions.ZoomIn);
        await Check(Vector2.One);
        await PressKey(ContentKeyFunctions.ZoomIn);
        await Check(Vector2.One / SharedContentEyeSystem.ZoomMod);
        await PressKey(ContentKeyFunctions.ResetZoom);
        await Check(Vector2.One);

        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var viewport = ui.ActiveScreen!.GetWidget<MainViewport>()!.Viewport;
            Assert.That(InputManager.IsKeyDown(Keyboard.Key.Alt), Is.False);
            Assert.That(Scroll(viewport, Vector2.UnitX), Is.False, "Horizontal trackpad scroll isn't zoom");
            Assert.That(Scroll(new ScalingViewport(), -Vector2.UnitY), Is.False, "Unconfigured viewports don't zoom");
            Assert.That(Scroll(viewport, -Vector2.UnitY), Is.True, "Plain scroll down zooms out");
        });
        await Check(new Vector2(1.2f));
        await Client.WaitAssertion(() =>
        {
            var viewport = Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!.GetWidget<MainViewport>()!.Viewport;
            Assert.That(Scroll(viewport, Vector2.UnitY), Is.True, "Plain scroll up zooms in");
        });
        await Check(Vector2.One);

        static bool Scroll(ScalingViewport viewport, Vector2 delta)
        {
            var args = new GUIMouseWheelEventArgs(delta, viewport, default, default, default, default);
            viewport.HandleZoomWheel(args);
            return args.Handled;
        }
    }

    private async Task Check(Vector2 expected)
    {
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<ContentEyeComponent>(SPlayer).TargetZoom, Is.EqualTo(expected));
            Assert.That(SEntMan.GetComponent<EyeComponent>(SPlayer).PvsScale, Is.EqualTo(1f));
            Assert.That(SEntMan.GetComponent<EyeComponent>(SPlayer).DrawFov, Is.True);
        });
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<ContentEyeComponent>(CPlayer).TargetZoom, Is.EqualTo(expected)));
    }
}
