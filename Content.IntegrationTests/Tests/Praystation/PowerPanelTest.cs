using Content.Client.Power.APC.UI;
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
            Assert.That(Find<GridContainer>(menu, "Readings").Visible, Is.False);
            Assert.That(Find<ProgressBar>(menu, "ChargeBar").Visible, Is.False);
            Assert.That(Find<Button>(menu, "BreakerButton").Disabled, Is.True);

            menu.UpdateState(new ApcBoundInterfaceState(false, 0, ApcExternalPowerState.Good, .75f, 600, true));
            Assert.That(Find<Label>(menu, "LoadingLabel").Visible, Is.False);
            Assert.That(Find<Label>(menu, "BreakerState").Text, Is.EqualTo(Loc.GetString("apc-menu-breaker-tripped")));
            Assert.That(Find<Button>(menu, "BreakerButton").Text, Is.EqualTo(Loc.GetString("apc-menu-action-reset")));
            Assert.That(Find<Label>(menu, "ExternalPowerStateLabel").Text, Is.EqualTo(Loc.GetString("apc-menu-power-state-good")));
            Assert.That(Find<ProgressBar>(menu, "ChargeBar").Value, Is.EqualTo(.75f));
            Assert.That(Find<Button>(menu, "BreakerButton").Disabled, Is.False);
        });
    }
}
