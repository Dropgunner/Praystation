using Content.Client.Light.EntitySystems;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CombatMode;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed class LightInteractionHintTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [Test]
    public async Task HintsFollowTheActiveHandAndReplicatedFixture()
    {
        var map = await CreateTestMap();
        var user = ServerSession!.AttachedEntity!.Value;
        EntityUid tube = default;
        NetEntity netUser = default, netTube = default, empty = default, full = default, incompatible = default;
        await Server.WaitAssertion(() =>
        {
            var pos = map.GridCoords;
            SEntMan.System<SharedTransformSystem>().SetCoordinates(user, pos);
            netUser = SEntMan.GetNetEntity(user);
            tube = SEntMan.SpawnAtPosition("LightTube", pos);
            netTube = SEntMan.GetNetEntity(tube);
            empty = SEntMan.GetNetEntity(SEntMan.SpawnAtPosition("PoweredlightEmpty", pos));
            full = SEntMan.GetNetEntity(SEntMan.SpawnAtPosition("Poweredlight", pos));
            incompatible = SEntMan.GetNetEntity(SEntMan.SpawnAtPosition("PoweredSmallLightEmpty", pos));
        });
        await RunTicksSync(5);

        LightInteractionHint Hint(NetEntity target)
        {
            var player = CEntMan.GetEntity(netUser);
            return CEntMan.System<LightInteractionHintSystem>()
                .GetHint((player, CEntMan.GetComponent<HandsComponent>(player)), CEntMan.GetEntity(target));
        }

        await Client.WaitAssertion(() =>
        {
            Assert.That(Hint(netTube), Is.EqualTo(LightInteractionHint.PickUp));
            Assert.That(Hint(empty), Is.EqualTo(LightInteractionHint.None));
        });

        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.GetComponent<HandsComponent>(user);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickup(user, tube, hands.ActiveHandId!), Is.True);
        });
        await RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            Assert.That(Hint(empty), Is.EqualTo(LightInteractionHint.Install));
            Assert.That(Hint(full), Is.EqualTo(LightInteractionHint.None));
            Assert.That(Hint(incompatible), Is.EqualTo(LightInteractionHint.None));
            Assert.That(Hint(netTube), Is.EqualTo(LightInteractionHint.None));
        });

        await Server.WaitPost(() => SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(user, true));
        await RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(Hint(empty), Is.EqualTo(LightInteractionHint.None)));

        await Server.WaitAssertion(() =>
        {
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(user, false);
            var hands = SEntMan.GetComponent<HandsComponent>(user);
            var firstHand = hands.ActiveHandId!;
            var otherHand = hands.SortedHands[0] == firstHand ? hands.SortedHands[1] : hands.SortedHands[0];
            Assert.That(SEntMan.System<SharedHandsSystem>().TrySetActiveHand((user, hands), otherHand), Is.True);
        });
        await RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(Hint(empty), Is.EqualTo(LightInteractionHint.None)));
    }
}
