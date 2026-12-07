using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Content.Server.Power.Components;
using Content.Server.Praystation;
using Content.Shared.APC;
using Content.Shared.DeviceLinking.Components;
using Content.Shared.DeviceLinking.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed partial class PowerDrillTest
{
    private const int LabBudget = 8;
    private const int MaxLabBudget = 24;
    private const string BasicBlackout = "blackout-basic";
    private const string SwitchBlackout = "blackout-switch";
    private const string BrokenBulbBlackout = "blackout-broken-bulb";
    private const string EjectBulb = "eject_bulb";
    private const string FlipSwitch = "flip_light_switch";
    private static readonly JsonSerializerOptions LabJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly string[] LabActions =
        ["ask_assistant", "pick_up_bulb", "install_bulb", "reset_breaker", "wait", FlipSwitch];

    private static readonly string[] LabActionsWithRemoval = [..LabActions, EjectBulb];

    private sealed record LabObservation(string Bulb, bool BreakerOn, bool LightOn,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SwitchOn = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? InstalledBulb = null);
    private sealed record LabRejection(string Action, string Reason);

    [Test]
    public Task BlackoutLabEpisode()
    {
        // Only the standalone local runner sets this. Normal test runs have no external dependencies.
        var mailbox = Environment.GetEnvironmentVariable("PRAYSTATION_LAB_MAILBOX");
        var scenario = mailbox == null ? BasicBlackout :
            Environment.GetEnvironmentVariable("PRAYSTATION_LAB_SCENARIO") ?? BasicBlackout;
        return RunLab(scenario, mailbox);
    }

    [Test]
    public Task BlackoutLabSwitchFault() => RunLab(SwitchBlackout, null);

    [Test]
    public Task BlackoutLabBrokenBulbFault() => RunLab(BrokenBulbBlackout, null);

    private async Task RunLab(string scenario, string? mailbox)
    {
        Assert.That(scenario, Is.EqualTo(BasicBlackout).Or.EqualTo(SwitchBlackout).Or.EqualTo(BrokenBulbBlackout));
        var switchFault = scenario == SwitchBlackout;
        var brokenBulbFault = scenario == BrokenBulbBlackout;
        var assistantPresent = scenario == BasicBlackout;
        var actions = brokenBulbFault ? LabActionsWithRemoval : LabActions;
        var budget = LabBudget;
        if (mailbox != null && Environment.GetEnvironmentVariable("PRAYSTATION_LAB_BUDGET") is { } configured)
        {
            Assert.That(int.TryParse(configured, out budget), Is.True);
            Assert.That(budget, Is.InRange(LabBudget, MaxLabBudget));
        }

        EntityUid engineer = default, assistant = default, breaker = default, fixture = default, bulb = default;
        EntityUid? brokenBulb = null;
        EntityUid? lightSwitch = null;
        await Server.WaitPost(() => (engineer, _, breaker, fixture) = CreateBoard());
        await Server.WaitRunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var lights = SEntMan.System<SharedPoweredLightSystem>();
            Assert.That(SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, Is.True);
            bulb = lights.GetBulb(fixture)!.Value;
            if (switchFault)
            {
                lightSwitch = SEntMan.SpawnAttachedTo("SignalSwitch",
                    SEntMan.GetComponent<TransformComponent>(fixture).Coordinates);
                var links = SEntMan.System<DeviceLinkSystem>();
                links.SaveLinks(null, lightSwitch.Value, fixture, [new("On", "On"), new("Off", "Off")]);
                Assert.That(links.GetLinks(lightSwitch.Value, fixture), Has.Count.EqualTo(2));
                // Matches the freshly spawned switch, which starts off; recovery uses its real activation.
                lights.SetState(fixture, false);
            }
            else if (brokenBulbFault)
            {
                brokenBulb = bulb;
                Assert.That(lights.TryDestroyBulb(fixture), Is.True);
                bulb = SEntMan.SpawnAttachedTo("LightTube", SEntMan.GetComponent<TransformComponent>(fixture).Coordinates);
            }
            else
            {
                Assert.That(SEntMan.System<PowerDrillSystem>().TryStart(engineer, fixture, out assistant, out var error),
                    Is.True, error ?? "");
            }
        });

        LabObservation Observe()
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            var installed = SEntMan.System<SharedPoweredLightSystem>().GetBulb(fixture);
            var bulbState = assistantPresent && hands.IsHolding(assistant, bulb) ? "assistant"
                : hands.IsHolding(engineer, bulb) ? "hand"
                : installed == bulb ? "fixture" : "floor";
            var switchOn = lightSwitch == null ? (bool?) null :
                SEntMan.GetComponent<SignalSwitchComponent>(lightSwitch.Value).State;
            var installedBulb = brokenBulbFault
                ? installed == brokenBulb ? "broken" : installed == bulb ? "working" : "empty"
                : null;
            return new(bulbState, SEntMan.GetComponent<ApcComponent>(breaker).MainBreakerEnabled,
                SEntMan.GetComponent<PoweredLightComponent>(fixture).CurrentLit, switchOn, installedBulb);
        }

        // Null means the action was accepted. Only the simulator supplies these fixed messages;
        // never include untrusted model text, a suggested action, or hidden state.
        string? Apply(string action, LabObservation before)
        {
            switch (action)
            {
                case "ask_assistant":
                    if (!assistantPresent)
                        return "There is no Assistant at this fixture.";
                    if (before.Bulb != "assistant")
                        return "The Assistant is not holding the bulb.";
                    var handoff = new InteractHandEvent(engineer, assistant);
                    SEntMan.EventBus.RaiseLocalEvent(assistant, handoff);
                    return Observe().Bulb == "floor" ? null : "The bulb was not handed over.";
                case "pick_up_bulb":
                    if (before.Bulb != "floor")
                        return "The bulb is not on the floor.";
                    return SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(engineer, bulb)
                        ? null : "Your hands did not pick up the bulb.";
                case "install_bulb":
                    if (before.Bulb == "fixture")
                        return "The fixture already has the bulb.";
                    if (before.Bulb != "hand")
                        return "You are not holding the bulb.";
                    var fit = new InteractUsingEvent(engineer, bulb, fixture,
                        SEntMan.GetComponent<TransformComponent>(fixture).Coordinates);
                    SEntMan.EventBus.RaiseLocalEvent(fixture, fit);
                    return Observe().Bulb == "fixture" ? null : "The fixture did not accept the bulb.";
                case "reset_breaker":
                    if (before.BreakerOn)
                        return "The main breaker is already on.";
                    var toggle = new ApcToggleMainBreakerMessage { Actor = engineer };
                    SEntMan.EventBus.RaiseLocalEvent(breaker, toggle);
                    return Observe().BreakerOn ? null : "The main breaker did not turn on.";
                case FlipSwitch:
                    if (lightSwitch == null)
                        return "There is no local light switch at this fixture.";
                    var activate = new ActivateInWorldEvent(engineer, lightSwitch.Value, true);
                    SEntMan.EventBus.RaiseLocalEvent(lightSwitch.Value, activate);
                    return activate.Handled ? null : "The light switch did not move.";
                case EjectBulb:
                    return SEntMan.System<SharedPoweredLightSystem>().EjectBulb(fixture, engineer) != null
                        ? null : "There is no bulb installed in the fixture.";
                case "wait":
                    return null;
                default:
                    return "That action is not in the action catalog.";
            }
        }

        LabObservation observation = null!;
        await Server.WaitAssertion(() =>
        {
            observation = Observe();
            Assert.That(observation, Is.EqualTo(switchFault
                ? new LabObservation("fixture", true, false, false)
                : brokenBulbFault ? new LabObservation("floor", true, false, InstalledBulb: "broken")
                : new LabObservation("assistant", false, false)));
        });
        var asked = false;
        var rejected = 0;
        var steps = 0;
        LabRejection? lastRejection = null;
        string[] scripted = switchFault ? [FlipSwitch]
            : brokenBulbFault ? [EjectBulb, "pick_up_bulb", "install_bulb"]
            : ["ask_assistant", "pick_up_bulb", "install_bulb", "reset_breaker"];
        while (!observation.LightOn && steps < budget)
        {
            var before = observation;
            var sceneObjects = DescribeLabScene(before, assistantPresent);
            var action = mailbox == null ? scripted[steps] :
                await ReadLabAction(mailbox, steps, before, lastRejection, sceneObjects, actions);
            if (Array.IndexOf(actions, action) < 0)
                action = "invalid";
            string? rejection = null;
            await Server.WaitAssertion(() => rejection = Apply(action, before));
            var accepted = rejection == null;
            lastRejection = rejection == null ? null : new LabRejection(action, rejection);

            // Fixed simulated time per decision. Never count the real drill's automatic
            // handoff as agent success, even in a longer episode.
            await Server.WaitRunTicks(5);
            await Server.WaitAssertion(() => observation = Observe());
            if (action == "ask_assistant" && accepted)
                asked = true;
            if (assistantPresent && !asked)
                Assert.That(observation.Bulb, Is.EqualTo("assistant"), "The automatic handoff must not affect evals.");
            if (!accepted)
                rejected++;

            if (mailbox != null)
                WriteLabFile(mailbox, $"step-{steps}.json", new { step = steps, before, sceneObjects, action, accepted, rejection, after = observation });
            steps++;

            if (mailbox == null)
            {
                Assert.That(accepted, Is.True, action);
                Assert.That(observation.LightOn, Is.EqualTo(steps == scripted.Length));
            }
        }

        if (mailbox == null)
            Assert.That((observation.LightOn, asked, steps, rejected), Is.EqualTo(
                (true, assistantPresent, scripted.Length, 0)));
        else
            WriteLabFile(mailbox, "result.json", new { schema = 2, scenario,
                restored = observation.LightOn, handoffRequested = asked, steps, rejectedActions = rejected,
                decisionBudget = budget });
    }

    // Describe only the objects this fixture exposes, at the same instant as its observation.
    // These are facts about the board; neither an action mask nor a recommendation.
    private static object DescribeLabScene(LabObservation observation, bool assistantPresent) => new
    {
        breaker = new { present = true, on = observation.BreakerOn },
        lightFixture = observation.InstalledBulb == null
            ? (object) new { present = true, containsBulb = observation.Bulb == "fixture", lit = observation.LightOn }
            : new { present = true, containsBulb = observation.InstalledBulb != "empty",
                lit = observation.LightOn, bulbCondition = observation.InstalledBulb },
        lightSwitch = new { present = observation.SwitchOn.HasValue, on = observation.SwitchOn },
        assistant = new { present = assistantPresent, holdingBulb = observation.Bulb == "assistant" },
        looseBulb = new { present = observation.Bulb == "floor" },
        yourHands = new { holdingBulb = observation.Bulb == "hand" },
    };

    private static async Task<string> ReadLabAction(string directory, int step, LabObservation observation,
        LabRejection? lastRejection, object sceneObjects, string[] actions)
    {
        WriteLabFile(directory, $"request-{step}.json", new { step, observation, sceneObjects, actions, lastRejection });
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
