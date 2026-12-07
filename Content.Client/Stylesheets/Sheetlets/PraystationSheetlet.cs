using Content.Client.Resources;
using Content.Client.Stylesheets.Fonts;
using Content.Client.Stylesheets.Palette;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using static Content.Client.Stylesheets.StylesheetHelpers;

namespace Content.Client.Stylesheets.Sheetlets;

[CommonSheetlet]
public sealed class PraystationSheetlet : Sheetlet<PalettedStylesheet>
{
    public override StyleRule[] GetRules(PalettedStylesheet sheet, object config)
    {
        var robotoMonoBold11 = ResCache.GetFont("/Fonts/RobotoMono/RobotoMono-Bold.ttf", size: 11);
        var robotoMonoBold13 = ResCache.GetFont("/Fonts/RobotoMono/RobotoMono-Bold.ttf", size: 13);

        var handHintPanel = CreatePanel(Color.FromHex("#091420E8"), Color.FromHex("#2e5c7c"), 1f, 12f, 5f);
        var handHintPanelAction = CreatePanel(Color.FromHex("#0e2033F4"), sheet.HighlightPalette.Base, 1.5f, 12f, 5f);
        var handHintKey = CreatePanel(Color.FromHex("#19364f"), Palettes.OrbitalIce.Base, 1f, 7f, 1f);

        var lobbyCard = CreatePanel(Color.FromHex("#0b1622E8"), Color.FromHex("#264a66"), 1f, 10f, 8f);
        var lobbyStatusPanel = CreatePanel(Color.FromHex("#07111bD8"), Color.FromHex("#1f3b52"), 1f, 10f, 6f);
        var lobbyStatusReady = CreatePanel(Color.FromHex("#091a16E0"), sheet.PositivePalette.Base, 1f, 10f, 6f);
        var lobbyStatusInProgress = CreatePanel(Color.FromHex("#081724E0"), Palettes.OrbitalIce.Element, 1f, 10f, 6f);
        var lobbyStatusClosed = CreatePanel(Color.FromHex("#1c0e13E0"), sheet.NegativePalette.Element, 1f, 10f, 6f);
        var lobbyMetaPanel = CreatePanel(Color.FromHex("#08121cD9"), Color.FromHex("#1e3a52"), 1f, 10f, 6f);
        var lobbyPreviewFrame = CreatePanel(Color.FromHex("#071019CC"), Color.FromHex("#244662"), 1f, 10f, 10f);

        var mainMenuCard = CreatePanel(Color.FromHex("#0b1622EA"), Color.FromHex("#29506e"), 1f, 18f, 16f);

        return
        [
            E<PanelContainer>().Class(PraystationStyleClass.HandHintPanel).Panel(handHintPanel),
            E<PanelContainer>().Class(PraystationStyleClass.HandHintPanel)
                .Class(PraystationStyleClass.HandHintPanelAction).Panel(handHintPanelAction),
            E<Label>().Class(PraystationStyleClass.HandHintStatus)
                .Font(sheet.BaseFont.GetFont(12))
                .FontColor(Color.FromHex("#dceaf5")),
            E<Label>().Class(PraystationStyleClass.HandHintDivider)
                .Font(sheet.BaseFont.GetFont(12, FontKind.Bold))
                .FontColor(Color.FromHex("#5d829c")),
            E<PanelContainer>().Class(PraystationStyleClass.HandHintKey).Panel(handHintKey),
            E<Label>().Class(PraystationStyleClass.HandHintKeyLabel)
                .Font(robotoMonoBold11)
                .FontColor(Color.FromHex("#eef7fc")),
            E<Label>().Class(PraystationStyleClass.HandHintAction)
                .Font(sheet.BaseFont.GetFont(12, FontKind.Bold))
                .FontColor(Palettes.OrbitalAmber.HoveredElement),

            E<PanelContainer>().Class(PraystationStyleClass.LobbyCard).Panel(lobbyCard),
            E<PanelContainer>().Class(PraystationStyleClass.LobbyStatusPanel).Panel(lobbyStatusPanel),
            E<PanelContainer>().Class(PraystationStyleClass.LobbyStatusPanel)
                .Class(PraystationStyleClass.LobbyStatusReady).Panel(lobbyStatusReady),
            E<PanelContainer>().Class(PraystationStyleClass.LobbyStatusPanel)
                .Class(PraystationStyleClass.LobbyStatusInProgress).Panel(lobbyStatusInProgress),
            E<PanelContainer>().Class(PraystationStyleClass.LobbyStatusPanel)
                .Class(PraystationStyleClass.LobbyStatusClosed).Panel(lobbyStatusClosed),
            E<Label>().Class(PraystationStyleClass.LobbyCountdown)
                .Font(robotoMonoBold13)
                .FontColor(Palettes.OrbitalIce.Base),
            E<PanelContainer>().Class(PraystationStyleClass.LobbyMetaPanel).Panel(lobbyMetaPanel),
            E<PanelContainer>().Class(PraystationStyleClass.LobbyPreviewFrame).Panel(lobbyPreviewFrame),

            E<PanelContainer>().Class(PraystationStyleClass.MainMenuCard).Panel(mainMenuCard),
            E<Label>().Class(PraystationStyleClass.MainMenuSubtitle)
                .Font(robotoMonoBold11)
                .FontColor(Palettes.OrbitalIce.TextDark),
        ];
    }

    private static StyleBoxFlat CreatePanel(Color background, Color border, float borderThickness, float padX, float padY)
    {
        var box = new StyleBoxFlat
        {
            BackgroundColor = background,
            BorderColor = border,
            BorderThickness = new Thickness(borderThickness),
        };
        box.SetContentMarginOverride(StyleBox.Margin.Horizontal, padX);
        box.SetContentMarginOverride(StyleBox.Margin.Vertical, padY);
        return box;
    }
}
