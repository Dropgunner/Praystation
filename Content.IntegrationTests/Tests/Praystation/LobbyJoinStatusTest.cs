using Content.Client.Lobby.UI;
using Content.IntegrationTests.Fixtures;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed class LobbyJoinStatusTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true };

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
            }
        });
    }
}
