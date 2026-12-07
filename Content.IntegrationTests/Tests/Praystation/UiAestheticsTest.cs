using Content.Client.MainMenu.UI;
using Content.Client.Lobby.UI;
using Content.Client.Stylesheets;
using Content.Client.Stylesheets.Palette;
using Content.Client.Stylesheets.Stylesheets;
using Content.Client.UserInterface.Systems.Hotbar.Widgets;
using Content.IntegrationTests.Fixtures;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed class UiAestheticsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true };

    [Test]
    public async Task StylesheetsLoadWithoutUnusedSheetlets()
    {
        await Client.WaitAssertion(() =>
        {
            var styleMan = Client.ResolveDependency<IStylesheetManager>();
            Assert.That(styleMan.UnusedSheetlets, Is.Empty);
            Assert.That(styleMan.SheetNanotrasen, Is.Not.Null);
            Assert.That(styleMan.TryGetStylesheet("Nanotrasen", out var ntLoaded), Is.True);
            Assert.That(ntLoaded, Is.SameAs(styleMan.SheetNanotrasen));

            var ntSheet = new NanotrasenStylesheet(new BaseStylesheet.NoConfig(), (StylesheetManager) styleMan);
            Assert.That(ntSheet.PrimaryPalette, Is.EqualTo(Palettes.OrbitalSteel));
            Assert.That(ntSheet.SecondaryPalette, Is.EqualTo(Palettes.OrbitalSlate));
            Assert.That(ntSheet.PositivePalette, Is.EqualTo(Palettes.OrbitalEmerald));
            Assert.That(ntSheet.NegativePalette, Is.EqualTo(Palettes.OrbitalCrimson));
            Assert.That(ntSheet.HighlightPalette, Is.EqualTo(Palettes.OrbitalAmber));

            // Ensure MainMenuControl XAML and style rules instantiate cleanly too.
            var mainMenu = new MainMenuControl(
                Client.ResolveDependency<IResourceCache>(),
                Client.ResolveDependency<IConfigurationManager>());
            Assert.That(mainMenu.DirectConnectButton.HasStyleClass(StyleClass.Positive), Is.True);
        });
    }

    [Test]
    public async Task LobbyJoinStatusAppliesSemanticStyleClasses()
    {
        await Client.WaitAssertion(() =>
        {
            var lobby = new LobbyGui();

            Check(false, false, false, true, null);
            Check(false, true, false, false, PraystationStyleClass.LobbyStatusReady);
            Check(true, true, false, true, PraystationStyleClass.LobbyStatusInProgress);
            Check(true, true, true, false, PraystationStyleClass.LobbyStatusClosed);
            Check(true, false, false, true, PraystationStyleClass.LobbyStatusInProgress);
            Check(false, false, true, true, null);

            void Check(bool roundStarted, bool ready, bool lateJoinDisallowed, bool expectPositive, string? expectStatusClass)
            {
                lobby.SetJoinStatus(roundStarted, ready, lateJoinDisallowed);
                Assert.That(lobby.ReadyButton.HasStyleClass(StyleClass.Positive), Is.EqualTo(expectPositive));

                var statusClasses = new[]
                {
                    PraystationStyleClass.LobbyStatusReady,
                    PraystationStyleClass.LobbyStatusInProgress,
                    PraystationStyleClass.LobbyStatusClosed,
                };

                foreach (var cls in statusClasses)
                {
                    Assert.That(lobby.JoinStatusPanel.HasStyleClass(cls), Is.EqualTo(cls == expectStatusClass));
                }
            }
        });
    }

    [Test]
    public async Task HotbarHandHintRendersStructuredActionBadge()
    {
        await Client.WaitAssertion(() =>
        {
            var hotbar = new HotbarGui();

            hotbar.SetHandHint("Active hand: Right (empty)", "Click", "Pick up bulb");
            Assert.That(hotbar.HandHintPanel.Visible, Is.True);
            Assert.That(hotbar.HandHintPanel.HasStyleClass(PraystationStyleClass.HandHintPanelAction), Is.True);
            Assert.That(hotbar.HandHintLabel.Text, Is.EqualTo("Active hand: Right (empty)"));
            Assert.That(hotbar.HandHintActionGroup.Visible, Is.True);
            Assert.That(hotbar.HandHintKeyLabel.Text, Is.EqualTo("Click"));
            Assert.That(hotbar.HandHintActionLabel.Text, Is.EqualTo("Pick up bulb"));

            hotbar.SetHandHint("Active hand: Left (light tube)");
            Assert.That(hotbar.HandHintPanel.Visible, Is.True);
            Assert.That(hotbar.HandHintPanel.HasStyleClass(PraystationStyleClass.HandHintPanelAction), Is.False);
            Assert.That(hotbar.HandHintLabel.Text, Is.EqualTo("Active hand: Left (light tube)"));
            Assert.That(hotbar.HandHintActionGroup.Visible, Is.False);

            hotbar.SetHandHint(null);
            Assert.That(hotbar.HandHintPanel.Visible, Is.False);
            Assert.That(hotbar.HandHintActionGroup.Visible, Is.False);
            Assert.That(hotbar.HandHintPanel.HasStyleClass(PraystationStyleClass.HandHintPanelAction), Is.False);
        });
    }
}
