using System.IO;
using System.Text.Json;
using System.Threading;
using Content.Server.Power.Components;
using Content.Server.Praystation;
using Content.Shared.APC;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed partial class PowerDrillTest
{
    private const int LabBudget = 8;
    private static readonly JsonSerializerOptions LabJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly string[] LabActions = ["ask_assistant", "pick_up_bulb", "install_bulb", "reset_breaker", "wait"];

    private sealed record LabObservation(string Bulb, bool BreakerOn, bool LightOn);

    [Test]
    public async Task BlackoutLabEpisode()
    {
        // Only the standalone local runner sets this. Normal test runs have no external dependencies.
        var mailbox = Environment.GetEnvironmentVariable("PRAYSTATION_LAB_MAILBOX");
        EntityUid engineer = default, assistant = default, breaker = default, fixture = default, bulb = default;
        await Server.WaitPost(() => (engineer, _, breaker, fixture) = CreateBoard());
        await Server.WaitRunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var lights = SEntMan.System<SharedPoweredLightSystem>();
            bulb = lights.GetBulb(fixture)!.Value;
            Assert.That(SEntMan.System<PowerDrillSystem>().TryStart(engineer, fixture, out assistant, out var error),
                Is.True, error ?? "");
        });

        LabObservation Observe()
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            var bulbState = hands.IsHolding(assistant, bulb) ? "assistant"
                : hands.IsHolding(engineer, bulb) ? "hand"
                : SEntMan.System<SharedPoweredLightSystem>().GetBulb(fixture) == bulb ? "fixture" : "floor";
            return new(bulbState, SEntMan.GetComponent<ApcComponent>(breaker).MainBreakerEnabled,
                SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit);
        }

        bool Apply(string action, LabObservation before)
        {
            switch (action)
            {
                case "ask_assistant" when before.Bulb == "assistant":
                    var handoff = new InteractHandEvent(engineer, assistant);
                    SEntMan.EventBus.RaiseLocalEvent(assistant, handoff);
                    return Observe().Bulb == "floor";
                case "pick_up_bulb" when before.Bulb == "floor":
                    return SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(engineer, bulb);
                case "install_bulb" when before.Bulb == "hand":
                    var fit = new InteractUsingEvent(engineer, bulb, fixture,
                        SEntMan.GetComponent<TransformComponent>(fixture).Coordinates);
                    SEntMan.EventBus.RaiseLocalEvent(fixture, fit);
                    return Observe().Bulb == "fixture";
                case "reset_breaker" when !before.BreakerOn:
                    var toggle = new ApcToggleMainBreakerMessage { Actor = engineer };
                    SEntMan.EventBus.RaiseLocalEvent(breaker, toggle);
                    return Observe().BreakerOn;
                case "wait":
                    return true;
                default:
                    return false;
            }
        }

        LabObservation observation = null!;
        await Server.WaitAssertion(() =>
        {
            observation = Observe();
            Assert.That(observation, Is.EqualTo(new LabObservation("assistant", false, false)));
        });
        var asked = false;
        var rejected = 0;
        var steps = 0;
        while (!observation.LightOn && steps < LabBudget)
        {
            var before = observation;
            var action = mailbox == null ? LabActions[steps] : await ReadLabAction(mailbox, steps, before);
            var accepted = false;
            await Server.WaitAssertion(() => accepted = Apply(action, before));

            // Fixed simulated time per decision. Wall-clock policy latency doesn't run down the
            // drill's handoff timer; eight steps finish long before its normal 15-second fallback.
            await Server.WaitRunTicks(5);
            await Server.WaitAssertion(() => observation = Observe());
            if (action == "ask_assistant" && accepted)
                asked = true;
            if (!accepted)
                rejected++;

            if (mailbox != null)
                WriteLabFile(mailbox, $"step-{steps}.json", new { step = steps, before, action, accepted, after = observation });
            steps++;

            if (mailbox == null)
            {
                Assert.That(accepted, Is.True, action);
                Assert.That(observation.LightOn, Is.EqualTo(steps == 4));
            }
        }

        if (mailbox == null)
            Assert.That((observation.LightOn, asked, steps, rejected), Is.EqualTo((true, true, 4, 0)));
        else
            WriteLabFile(mailbox, "result.json", new { schema = 1, scenario = "blackout-basic",
                restored = observation.LightOn, handoffRequested = asked, steps, rejectedActions = rejected });
    }

    private static async Task<string> ReadLabAction(string directory, int step, LabObservation observation)
    {
        WriteLabFile(directory, $"request-{step}.json", new { step, observation, actions = LabActions });
        var response = Path.Combine(directory, $"action-{step}.json");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        while (!File.Exists(response))
            await Task.Delay(25, timeout.Token);

        return JsonSerializer.Deserialize<string>(File.ReadAllText(response)) ?? "";
    }

    private static void WriteLabFile(string directory, string name, object value)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, LabJson));
        File.Move(path + ".tmp", path);
    }
}
