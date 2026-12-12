using System.Linq;
using Content.Client.Power.APC.UI;
using Content.Client.UserInterface.Systems.Hands;
using Content.Shared.Input;
using Robust.Client.Input;
using Robust.Shared.Input;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Power.EntitySystems;
using Content.Server.Praystation;
using Content.Shared.APC;
using Content.Shared.Inventory;
using Robust.Client.UserInterface;

using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed class PowerPanelTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(true)]
    [TestCase(false)]
    public async Task PowerPanelClickRespectsAccessAndChangesTheRealLight(bool engineer)
    {
        BlackoutBoardSystem.Board board = default!;
        var boards = SEntMan.System<BlackoutBoardSystem>();
        await Server.WaitPost(() =>
        {
            board = boards.Create(includeVisitor: false);
            var position = SEntMan.GetComponent<TransformComponent>(board.Engineer).Coordinates;
            Transform.SetCoordinates(SPlayer, position);
            SEntMan.DeleteEntity(board.Engineer);
            if (engineer)
            {
                var inventory = SEntMan.System<InventorySystem>();
                var uniform = SEntMan.SpawnAttachedTo("ClothingUniformJumpsuitEngineering", position);
                var pda = SEntMan.SpawnAttachedTo("EngineerPDA", position);
                Assert.That(inventory.TryEquip(SPlayer, uniform, "jumpsuit"), Is.True);
                Assert.That(inventory.TryEquip(SPlayer, pda, "id"), Is.True);
            }

            Target = SEntMan.GetNetEntity(board.Breaker);
        });
        await RunTicks(12);
        await Server.WaitAssertion(() =>
        {
            Assert.That(boards.IsLit(board), Is.True);
            SEntMan.System<ApcSystem>().ApcToggleBreaker(board.Breaker);
        });
        await RunTicks(8);
        await Server.WaitAssertion(() => Assert.That(boards.IsLit(board), Is.False));

        await Activate();
        await RunTicks(8);
        var menu = GetWindow<ApcMenu>();
        await Client.WaitAssertion(() =>
        {
            Assert.That(Find<Label>(menu, "BreakerState").Text, Is.EqualTo(Loc.GetString("apc-menu-breaker-off")));
            Assert.That(Find<Button>(menu, "BreakerButton").Text, Is.EqualTo(Loc.GetString("apc-menu-action-on")));
            Assert.That(Find<Label>(menu, "AccessNotice").Visible, Is.EqualTo(!engineer));
            Assert.That(Find<Button>(menu, "BreakerButton").Disabled, Is.EqualTo(!engineer));
        });

        await ClickControl(Find<Button>(menu, "BreakerButton"));
        await RunTicks(12);

        await Server.WaitAssertion(() => Assert.That(boards.IsLit(board), Is.EqualTo(engineer)));
        await Client.WaitAssertion(() => Assert.That(Find<Label>(menu, "BreakerState").Text,
            Is.EqualTo(Loc.GetString(engineer ? "apc-menu-breaker-on" : "apc-menu-breaker-off"))));
    }

    [Test]
    public async Task OpenPanelFollowsEquippedIdWithoutTogglingBreaker()
    {
        var boards = SEntMan.System<BlackoutBoardSystem>();
        var gear = SEntMan.System<InventorySystem>();
        BlackoutBoardSystem.Board board = default!;
        EntityUid pda = default;
        await Server.WaitPost(() =>
        {
            board = boards.Create(includeVisitor: false);
            var position = SEntMan.GetComponent<TransformComponent>(board.Engineer).Coordinates;
            Transform.SetCoordinates(SPlayer, position);
            SEntMan.DeleteEntity(board.Engineer);
            var uniform = SEntMan.SpawnAttachedTo("ClothingUniformJumpsuitEngineering", position);
            pda = SEntMan.SpawnAttachedTo("EngineerPDA", position);
            Assert.That(gear.TryEquip(SPlayer, uniform, "jumpsuit"), Is.True);
            Target = SEntMan.GetNetEntity(board.Breaker);
        });
        await RunTicks(12);
        await Client.WaitAssertion(() =>
        {
            var input = Client.ResolveDependency<IInputManager>();
            var hands = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<HandsUIController>();
            var action = ContentKeyFunctions.ActivateItemInWorld;
            string Hint() => hands.GetPowerPanelHint(CPlayer, CTarget!.Value, "Hand");
            Assert.That(Hint(), Does.Contain(Loc.GetString("praystation-open-power-panel")));
            Assert.That(hands.GetPowerPanelHint(CPlayer, CPlayer, "Hand"), Is.Null);
            try
            {
                foreach (var key in input.GetKeyBindings(action).ToArray())
                    input.RemoveBinding(key, markModified: false);
                Assert.That(Hint(), Is.EqualTo(Loc.GetString("praystation-panel-unbound", ("hand", "Hand"))));
                var binding = input.RegisterBinding(new KeyBindingRegistration
                    { Function = action, BaseKey = Keyboard.Key.F10 }, markModified: false);
                Assert.That(Hint(), Does.Contain($"{binding.GetKeyString()} · {Loc.GetString("praystation-open-power-panel")}"));
            }
            finally
            {
                input.ResetBindingsFor(action);
            }
        });
        await Activate();
        await RunTicks(8);
        var menu = GetWindow<ApcMenu>();
        await Client.WaitAssertion(() =>
        {
            var hands = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<HandsUIController>();
            Assert.That(hands.GetPowerPanelHint(CPlayer, CTarget!.Value, "Hand"), Is.Null);
        });
        var button = Find<Button>(menu, "BreakerButton");
        var notice = Find<Label>(menu, "AccessNotice");
        Assert.That(button.Disabled && notice.Visible, Is.True);

        await Server.WaitAssertion(() => Assert.That(gear.TryEquip(SPlayer, pda, "id"), Is.True));
        await RunTicks(30);
        Assert.That(button.Disabled, Is.False);
        Assert.That(notice.Visible, Is.False);

        await Server.WaitAssertion(() => Assert.That(gear.TryUnequip(SPlayer, "id"), Is.True));
        await RunTicks(30);
        Assert.That(GetWindow<ApcMenu>(), Is.SameAs(menu));
        Assert.That(button.Disabled && notice.Visible, Is.True);
        await ClickControl(button);
        await RunTicks(10);
        await Server.WaitAssertion(() => Assert.That(boards.IsLit(board), Is.True));
    }

    private T Find<T>(Control parent, string name) where T : Control =>
        GetControlFromChildren<T>(ctrl => ctrl.Name == name, parent);

    [Test]
    public async Task WaitingAndTrippedStatesDoNotPretendTheRoomHasPower()
    {
        await Client.WaitAssertion(() =>
        {
            var menu = new ApcMenu();
            menu.SetAccessEnabled(true);
            Assert.That(Find<Label>(menu, "LoadingLabel").Visible, Is.True);
            Assert.That(Find<RichTextLabel>(menu, "DiagnosticNote").Visible, Is.False);
            Assert.That(Find<GridContainer>(menu, "Readings").Visible, Is.False);
            Assert.That(Find<ProgressBar>(menu, "ChargeBar").Visible, Is.False);
            Assert.That(Find<Button>(menu, "BreakerButton").Disabled, Is.True);

            menu.UpdateState(new ApcBoundInterfaceState(false, 0, ApcExternalPowerState.Good, .75f, 600, true));
            Assert.That(Find<Label>(menu, "LoadingLabel").Visible, Is.False);
            var note = Find<RichTextLabel>(menu, "DiagnosticNote");
            Assert.That(note.Visible, Is.True);
            Assert.That(note.GetMessage(), Is.EqualTo(Loc.GetString("apc-menu-note-tripped")));
            Assert.That(Find<Label>(menu, "BreakerState").Text, Is.EqualTo(Loc.GetString("apc-menu-breaker-tripped")));
            Assert.That(Find<Button>(menu, "BreakerButton").Text, Is.EqualTo(Loc.GetString("apc-menu-action-reset")));
            Assert.That(Find<Label>(menu, "ExternalPowerStateLabel").Text, Is.EqualTo(Loc.GetString("apc-menu-power-state-good")));
            Assert.That(Find<ProgressBar>(menu, "ChargeBar").Value, Is.EqualTo(.75f));
            Assert.That(Find<Button>(menu, "BreakerButton").Disabled, Is.False);

            CheckNote(false, ApcExternalPowerState.Good, 0, "apc-menu-note-off");
            CheckNote(true, ApcExternalPowerState.None, 50, "apc-menu-note-backup");
            CheckNote(true, ApcExternalPowerState.None, 0, "apc-menu-note-no-supply");
            CheckNote(true, ApcExternalPowerState.Good, 0, "apc-menu-note-idle");
            CheckNote(true, ApcExternalPowerState.Good, 50, "apc-menu-note-supplying");

            void CheckNote(bool on, ApcExternalPowerState supply, int power, string key)
            {
                menu.UpdateState(new ApcBoundInterfaceState(on, power, supply, .75f, 600, false));
                Assert.That(note.GetMessage(), Is.EqualTo(Loc.GetString(key)));
            }
        });
    }
}
