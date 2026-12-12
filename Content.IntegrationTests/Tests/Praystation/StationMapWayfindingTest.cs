using System.Linq;
using System.Numerics;
using Content.Client.Pinpointer.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Pinpointer;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed class StationMapWayfindingTest : GameTest
{
    [Test]
    public async Task SelectingThenSearchingKeepsDestinationAndMapLocationSeparate()
    {
        StationMapWindow window = default!;
        Button room = default!;
        NavMapControl map = default!;
        EntityUid grid = default;
        EntityUid here = default;
        await Client.WaitAssertion(() =>
        {
            grid = CEntMan.Spawn(null);
            here = CEntMan.Spawn(null);
            var markers = CEntMan.AddComponent<NavMapComponent>(grid);
            var remote = CEntMan.GetNetEntity(here);
            markers.Beacons[remote] = new(remote, Color.Green, "Engineering Lobby", new Vector2(6, 8));

            window = new StationMapWindow();
            window.Set("Test station", grid, here);
            window.OpenCentered();
            map = window.FindControl<NavMapControl>("NavMapScreen");
            room = window.FindControl<BoxContainer>("BeaconButtons").Children.OfType<StationMapBeaconControl>()
                .Single().FindControl<Button>("MainButton");
            Assert.That(window.FindControl<Button>("CenterDestination").Disabled, Is.True);
        });
        await Pair.RunTicksSync(3);
        var pointer = new ScreenCoordinates(room.GlobalPixelPosition + room.PixelSize / 2, room.Window?.Id ?? default);
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await Client.DoGuiEvent(room, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                state, pointer, default, pointer.Position / room.UIScale - room.GlobalPosition,
                pointer.Position - room.GlobalPixelPosition));
            await Pair.RunTicksSync(1);
        }

        await Client.WaitAssertion(() =>
        {
            Assert.That(map.TrackedCoordinates[new EntityCoordinates(here, Vector2.Zero)].Color, Is.EqualTo(Color.Cyan));
            Assert.That(map.TrackedCoordinates[new EntityCoordinates(grid, 6, 8)].Color, Is.EqualTo(Color.Yellow));
            Assert.That(window.FindControl<Button>("CenterDestination").Disabled, Is.False);
            window.OnFilterChanged("nothing matches");
            Assert.That(map.TrackedCoordinates.Count, Is.EqualTo(2), "Filtering should not clear the destination.");
            window.Set("Test station", grid, null);
            Assert.That(map.TrackedCoordinates, Is.Empty, "Resetting the map should discard old markers.");
            Assert.That(window.FindControl<Button>("CenterLocation").Visible, Is.False);
            window.Close();
            CEntMan.DeleteEntity(here);
            CEntMan.DeleteEntity(grid);
        });
    }
}
