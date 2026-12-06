using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Server.Power.Components;
using Content.Server.Praystation;
using Content.Shared.APC;
using Content.Shared.Coordinates;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed partial class PowerDrillTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [Test]
    public async Task AssistantHandoffAndEngineerRestoreRealPower()
    {
        EntityUid engineer = default, assistant = default, visitor = default;
        EntityUid breaker = default, fixture = default, bulb = default;

        void BuildFixture() => (engineer, visitor, breaker, fixture) = CreateBoard();

        await Server.WaitPost(BuildFixture);

        await Server.WaitRunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var powerDrill = SEntMan.System<PowerDrillSystem>();
            var hands = SEntMan.System<SharedHandsSystem>();
            var lights = SEntMan.System<SharedPoweredLightSystem>();
            var light = SEntMan.GetComponent<PoweredLightComponent>(fixture);
            Assert.That(light.CurrentLit, Is.True, "The fixture must start lit on the real APC network");
            bulb = lights.GetBulb(fixture)!.Value;

            Assert.That(powerDrill.TryStart(engineer, fixture, out assistant, out var error), Is.True, error ?? "");
            Assert.That(SEntMan.GetComponent<ApcComponent>(breaker).MainBreakerEnabled, Is.False);
            Assert.That(light.CurrentLit, Is.False);
            Assert.That(hands.IsHolding(assistant, bulb), Is.True);

            Assert.That(powerDrill.TryStart(engineer, fixture, out _, out _), Is.False);
            var wrongUser = new InteractHandEvent(visitor, assistant);
            SEntMan.EventBus.RaiseLocalEvent(assistant, wrongUser);
            Assert.That(hands.IsHolding(assistant, bulb), Is.True);

            var handoff = new InteractHandEvent(engineer, assistant);
            SEntMan.EventBus.RaiseLocalEvent(assistant, handoff);
            Assert.That(handoff.Handled, Is.True);
            Assert.That(hands.IsHolding(assistant, bulb), Is.False);
            Assert.That(hands.TryPickupAnyHand(engineer, bulb), Is.True);

            var fitBulb = new InteractUsingEvent(engineer, bulb, fixture, SEntMan.GetComponent<TransformComponent>(fixture).Coordinates);
            SEntMan.EventBus.RaiseLocalEvent(fixture, fitBulb);
            Assert.That(fitBulb.Handled, Is.True);
        });

        await Server.WaitRunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.False,
                "Installing a bulb is not enough while the breaker is off");

            var rejectedToggle = new ApcToggleMainBreakerMessage { Actor = visitor };
            SEntMan.EventBus.RaiseLocalEvent(breaker, rejectedToggle);
            Assert.That(SEntMan.GetComponent<ApcComponent>(breaker).MainBreakerEnabled, Is.False,
                "An unauthorised visitor cannot reset the breaker");

            var toggle = new ApcToggleMainBreakerMessage { Actor = engineer };
            SEntMan.EventBus.RaiseLocalEvent(breaker, toggle);
            Assert.That(SEntMan.GetComponent<ApcComponent>(breaker).MainBreakerEnabled, Is.True);
        });

        await Server.WaitRunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.True);
        });

        await Server.WaitPost(() => SEntMan.System<ServerGameTicker>().RestartRound());
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(assistant), Is.False, "Normal round restart clears the Assistant");
            Assert.That(SEntMan.EntityExists(fixture), Is.False);
        });

        await Server.WaitPost(BuildFixture);
        await Server.WaitRunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var powerDrill = SEntMan.System<PowerDrillSystem>();
            Assert.That(powerDrill.TryStartNearby(engineer, out var error), Is.True, error ?? "");
        });
    }

    private (EntityUid Engineer, EntityUid Visitor, EntityUid Breaker, EntityUid Fixture) CreateBoard()
    {
        var maps = SEntMan.System<SharedMapSystem>();
        maps.CreateMap(out var map);
        var grid = maps.CreateGridEntity(map);
        maps.SetTile(grid, Vector2i.Zero, new Tile(1));
        maps.SetTile(grid, new Vector2i(1, 0), new Tile(1));

        var breaker = SEntMan.SpawnAttachedTo("APCBasic", grid.Owner.ToCoordinates(0.5f, 0.5f));
        SEntMan.SpawnAttachedTo("CableApcExtension", grid.Owner.ToCoordinates(0.5f, 0.5f));
        var fixture = SEntMan.SpawnAttachedTo("Poweredlight", grid.Owner.ToCoordinates(1.5f, 0.5f));
        var engineer = SEntMan.SpawnAttachedTo("MobHuman", grid.Owner.ToCoordinates(1f, 0.5f));
        var visitor = SEntMan.SpawnAttachedTo("MobHuman", grid.Owner.ToCoordinates(1f, 0.5f));

        var inventory = SEntMan.System<InventorySystem>();
        var uniform = SEntMan.SpawnAttachedTo("ClothingUniformJumpsuitEngineering", grid.Owner.ToCoordinates());
        var pda = SEntMan.SpawnAttachedTo("EngineerPDA", grid.Owner.ToCoordinates());
        Assert.That(inventory.TryEquip(engineer, uniform, "jumpsuit"), Is.True);
        Assert.That(inventory.TryEquip(engineer, pda, "id"), Is.True);
        return (engineer, visitor, breaker, fixture);
    }
}
