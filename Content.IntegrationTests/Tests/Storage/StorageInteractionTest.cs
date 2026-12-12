using Content.Client.UserInterface.Systems.Hotbar.Widgets;
using Content.Client.UserInterface.Systems.Storage.Controls;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Input;
using Content.Shared.PDA;
using Content.Shared.Storage;
using Content.Shared.Timing.Components;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Storage;

public sealed class StorageInteractionTest : InteractionTest
{
    /// <summary>
    /// Check that players can interact with items in storage if the storage UI is open
    /// </summary>
    [Test]
    public async Task UiInteractTest()
    {
        var sys = Server.System<SharedContainerSystem>();

        await SpawnTarget("ClothingBackpack");
        var backpack = ToServer(Target);

        // Initially no BUI is open.
        Assert.That(IsUiOpen(StorageComponent.StorageUiKey.Key), Is.False);
        Assert.That(IsUiOpen(PdaUiKey.Key), Is.False);

        await Server.WaitPost(() => SEntMan.RemoveComponent<UseDelayComponent>(STarget!.Value));
        await RunTicks(5);

        // Activating the backpack opens the UI
        await Activate();
        Assert.That(IsUiOpen(StorageComponent.StorageUiKey.Key), Is.True);
        Assert.That(IsUiOpen(PdaUiKey.Key), Is.False);

        // Activating it again closes the UI
        await Activate();
        Assert.That(IsUiOpen(StorageComponent.StorageUiKey.Key), Is.False);

        // Open it again
        await Activate();
        Assert.That(IsUiOpen(StorageComponent.StorageUiKey.Key), Is.True);

        // Pick up a PDA
        var pda = await PlaceInHands("PassengerPDA");
        var sPda = ToServer(pda);
        Assert.That(sys.IsEntityInContainer(sPda), Is.True);
        Assert.That(sys.TryGetContainingContainer((sPda, null), out var container));
        Assert.That(container!.Owner, Is.EqualTo(SPlayer));

        // Insert the PDA into the backpack
        await Interact();
        Assert.That(sys.TryGetContainingContainer((sPda, null), out container));
        Assert.That(container!.Owner, Is.EqualTo(backpack));

        // Use "e" / ActivateInWorld to open the PDA UI while it is still in the backpack.
        var ctrl = GetStorageControl(pda);
        await ClickControl(ctrl, ContentKeyFunctions.ActivateItemInWorld);
        await RunTicks(10);
        Assert.That(IsUiOpen(StorageComponent.StorageUiKey.Key), Is.True);
        Assert.That(IsUiOpen(PdaUiKey.Key), Is.True);

        // Click on the pda to pick it up and remove it from the backpack.
        await ClickControl(ctrl, ContentKeyFunctions.MoveStoredItem);
        await RunTicks(10);
        Assert.That(sys.TryGetContainingContainer((sPda, null), out container));
        Assert.That(container!.Owner, Is.EqualTo(SPlayer));

        // UIs should still be open
        Assert.That(IsUiOpen(StorageComponent.StorageUiKey.Key), Is.True);
        Assert.That(IsUiOpen(PdaUiKey.Key), Is.True);
    }

    [Test]
    public async Task OversizedItemStaysInHandWithoutOfferingAutomaticPlacement()
    {
        await SpawnTarget("ClothingBackpack");
        await Activate();
        var held = await PlaceInHands("ClothingBackpack");
        await RunTicks(8);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<Content.Client.Hands.Systems.HandsSystem>().GetActiveHandEntity(),
                Is.EqualTo(ToClient(held))));
        var window = GetControlFromChildren<StorageWindow>(w => w.StorageEntity == CTarget, GetWidget<HotbarGui>());
        Assert.That(window.VisibleInTree, Is.True);
        var grid = GetControlFromChildren<GridContainer>(control => control.Name == "BackgroundGrid", window);
        Assert.That(grid.GlobalRect.Contains(window.GlobalPosition + window.Size / 2), Is.True);
        await ClickControl(window, ContentKeyFunctions.MoveStoredItem);
        await RunTicks(5);

        var notice = GetControlFromChildren<Label>(label => label.Name == "PlacementMessage", window);
        var stow = GetControlFromChildren<Button>(button => button.Name == "StowInFreeSpace", window);
        await Client.WaitAssertion(() =>
        {
            Assert.That(notice.VisibleInTree, Is.True);
            Assert.That(notice.Text, Is.EqualTo(Loc.GetString("comp-storage-too-big")));
            Assert.That(stow.Visible, Is.False);
        });
        Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.EqualTo(ToServer(held)));
        await DeleteHeldEntity();
        await RunTicks(5);
        Assert.That(notice.VisibleInTree, Is.False);
    }

    /// <summary>
    /// Retrieve the control that corresponds to the given entity in the currently open storage UI.
    /// </summary>
    private ItemGridPiece GetStorageControl(NetEntity target)
    {
        var uid = ToClient(target);
        var hotbar = GetWidget<HotbarGui>();
        var storageContainer  = GetControlFromField<Control>(nameof(HotbarGui.SingleStorageContainer), hotbar);
        return GetControlFromChildren<ItemGridPiece>(c => c.Entity == uid, storageContainer);
    }
}
