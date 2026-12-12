using Content.Client.Lobby.UI;
using Content.Client.Praystation.UI;
using Content.Client.UserInterface.Systems.MenuBar.Widgets;
using System.Numerics;
using System.Linq;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Content.IntegrationTests.Fixtures;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed class LobbyJoinStatusTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true };

    [TestCase("station eng", "Station Engineer", "Engineering", true)]
    [TestCase("engineering station", "Station Engineer", "Engineering", true)]
    [TestCase("  ASSIST  ", "Assistant", "Civilian", true)]
    [TestCase("eng cargo", "Station Engineer", "Engineering", false)]
    [TestCase("", "Assistant", "Civilian", true)]
    public void JobSearchMatchesEveryTerm(string query, string job, string department, bool matches)
    {
        Assert.That(JobSearch.Matches(query, job, department), Is.EqualTo(matches));
    }

    [TestCase("StationEngineer", "praystation-controls-engineer-task")]
    [TestCase("Passenger", "praystation-controls-passenger-task")]
    [TestCase("Doctor", "praystation-controls-first-task")]
    [TestCase(null, "praystation-controls-first-task")]
    public void FirstShiftGuidanceMatchesServerJob(string? job, string key)
    {
        Robust.Shared.Prototypes.ProtoId<Content.Shared.Roles.JobPrototype>? id = job == null ? null : new(job);
        Assert.That(FirstRoundControls.TaskKey(id), Is.EqualTo(key));
    }

    [Test]
    public async Task NarrowMenuWrapsWithoutDroppingOrOverrunningButtons()
    {
        await Client.WaitAssertion(() =>
        {
            var menu = new GameTopMenuBar();
            var rack = menu.Children.OfType<WrapContainer>().Single();
            var buttons = rack.Children.Where(button => button.Visible).ToArray();
            Assert.That(buttons.Length, Is.GreaterThan(4));

            var narrow = Place(205);
            var wide = Place(740);
            Assert.That(narrow, Is.GreaterThan(1));
            Assert.That(wide, Is.EqualTo(1));

            int Place(int width)
            {
                menu.FitActionRack(width);
                menu.Measure(new Vector2(width, 550));
                menu.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(width, menu.DesiredSize.Y)));
                Assert.That(buttons.All(button => button.Position.X + button.Size.X <= width + 1), Is.True);
                return buttons.Select(button => button.Position.Y).Distinct().Count();
            }
        });
    }

    [Test]
    public async Task JoinPanelExplainsAvailableActionsAcrossRoundStates()
    {
        await Client.WaitAssertion(() =>
        {
            var lobby = new LobbyGui();

            Check(false, false, false, "ui-lobby-ready-up-button", "praystation-lobby-status-not-ready");
            Check(false, true, false, "praystation-lobby-cancel-ready", "praystation-lobby-status-ready");
            Check(true, true, false, "praystation-lobby-choose-job", "praystation-lobby-status-in-progress");
            Check(true, true, true, "praystation-lobby-join-closed", "praystation-lobby-status-closed");
            Check(true, false, false, "praystation-lobby-choose-job", "praystation-lobby-status-in-progress");
            // A stale late-join flag must not disable readiness between rounds.
            Check(false, false, true, "ui-lobby-ready-up-button", "praystation-lobby-status-not-ready");

            void Check(bool roundStarted, bool ready, bool lateJoinDisallowed, string buttonKey, string statusKey)
            {
                lobby.SetJoinStatus(roundStarted, ready, lateJoinDisallowed);
                Assert.That(lobby.ReadyButton.Text, Is.EqualTo(Loc.GetString(buttonKey)));
                Assert.That(lobby.JoinStatus.GetMessage(), Is.EqualTo(Loc.GetString(statusKey)));
                Assert.That(lobby.ReadyButton.Disabled, Is.EqualTo(roundStarted && lateJoinDisallowed));
                Assert.That(lobby.ReadyButton.ToggleMode, Is.False);
                Assert.That(lobby.ObserveButton.Disabled, Is.EqualTo(!roundStarted));
                Assert.That(lobby.JobPreferencesButton.Visible, Is.EqualTo(!roundStarted));
            }
        });
    }
}
