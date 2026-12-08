using System.Linq;

using System.IO;
using System.Text.Json;
using System.Threading;
using Content.Server.Praystation;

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

    [Test]
    public Task BlackoutLabHandoffSurvivesDecisionDelay() => RunLab(BasicBlackout, null, dwellTicks: 600);

    [TestCase(true)]
    [TestCase(false)]
    public async Task CompoundFaultStaysDarkUntilBothRepairs(bool switchFirst)
    {
        var boards = SEntMan.System<BlackoutBoardSystem>();
        BlackoutBoardSystem.Board board = null!;
        BlackoutBoardSystem.Fault fault = null!;
        await Server.WaitPost(() => board = boards.Create(includeVisitor: false));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(boards.IsLit(board), Is.True);
            fault = boards.Start(board, BlackoutBoardSystem.Compound);
            Assert.That(boards.Observe(fault),
                Is.EqualTo(new BlackoutBoardSystem.Observation("floor", true, false, false, "broken")));
        });

        string[] bulbRepair = [EjectBulb, "pick_up_bulb", "install_bulb"];
        string[] actions = switchFirst ? [FlipSwitch, ..bulbRepair] : [..bulbRepair, FlipSwitch];
        for (var i = 0; i < actions.Length; i++)
        {
            var action = actions[i];
            var finished = i == actions.Length - 1;
            await Server.WaitAssertion(() => Assert.That(boards.Apply(fault, action, boards.Observe(fault)), Is.Null));
            await Pair.RunTicksSync(5);
            await Server.WaitAssertion(() => Assert.That(boards.IsLit(board), Is.EqualTo(finished), action));
        }
    }

    private async Task RunLab(string scenario, string? mailbox, int dwellTicks = 0)
    {
        Assert.That(scenario, Is.EqualTo(BasicBlackout).Or.EqualTo(SwitchBlackout).Or.EqualTo(BrokenBulbBlackout));
        var switchFault = scenario == SwitchBlackout;
        var brokenBulbFault = scenario == BrokenBulbBlackout;
        var assistantPresent = scenario == BasicBlackout;
        var budget = LabBudget;
        if (mailbox != null && Environment.GetEnvironmentVariable("PRAYSTATION_LAB_BUDGET") is { } configured)
        {
            Assert.That(int.TryParse(configured, out budget), Is.True);
            Assert.That(budget, Is.InRange(LabBudget, MaxLabBudget));
        }

        var boards = SEntMan.System<BlackoutBoardSystem>();
        BlackoutBoardSystem.Board board = null!;
        BlackoutBoardSystem.Fault fault = null!;
        await Server.WaitPost(() => board = boards.Create(includeVisitor: false));
        await Server.WaitRunTicks(5);
        BlackoutBoardSystem.Observation observation = null!;
        await Server.WaitAssertion(() =>
        {
            fault = boards.Start(board, scenario);
        });
        if (dwellTicks > 0)
            await Pair.RunTicksSync(dwellTicks);
        await Server.WaitAssertion(() =>
        {
            observation = boards.Observe(fault);
            Assert.That(observation, Is.EqualTo(switchFault
                ? new BlackoutBoardSystem.Observation("fixture", true, false, false)
                : brokenBulbFault ? new BlackoutBoardSystem.Observation("floor", true, false, InstalledBulb: "broken")
                : new BlackoutBoardSystem.Observation("assistant", false, false)));
        });
        var actions = fault.Catalog.ToArray();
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
            var sceneObjects = boards.Describe(fault, before);
            var action = mailbox == null ? scripted[steps] :
                await ReadLabAction(mailbox, steps, before, lastRejection, sceneObjects, actions);
            if (Array.IndexOf(actions, action) < 0)
                action = "invalid";
            string? rejection = null;
            await Server.WaitAssertion(() => rejection = boards.Apply(fault, action, before));
            var accepted = rejection == null;
            lastRejection = rejection == null ? null : new LabRejection(action, rejection);

            // Fixed simulated time per decision. Never count the real drill's automatic
            // handoff as agent success, even in a longer episode.
            await Server.WaitRunTicks(5);
            await Server.WaitAssertion(() => observation = boards.Observe(fault));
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

    private static async Task<string> ReadLabAction(string directory, int step, BlackoutBoardSystem.Observation observation,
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
