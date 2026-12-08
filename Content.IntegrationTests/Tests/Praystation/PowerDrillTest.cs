using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Server.Power.Components;
using Content.Server.Praystation;
using Content.Shared.APC;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.GameObjects;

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
        var board = SEntMan.System<BlackoutBoardSystem>().Create(includeVisitor: true);
        return (board.Engineer, board.Visitor, board.Breaker, board.Fixture);
    }
}
