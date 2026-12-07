# Praystation UI Aesthetics ("Orbital Telemetry")

Praystation updates the default client interface theme with an **Orbital Telemetry**
visual system derived from the project's branding palette
([`praystation-banner.png`](../Branding/praystation-banner.png)): deep orbital slate
surfaces, steel-blue primary controls, luminous ice-cyan status readouts, warm
amber-gold highlights, and crimson destructive actions.

## Palette and global stylesheet tokens

- **Orbital palettes** ([`Palettes.cs`](../../Content.Client/Stylesheets/Palette/Palettes.cs)):
  `OrbitalSteel` (`#3a739c`), `OrbitalSlate` (`#455b73` with `#101b27` background),
  `OrbitalAmber` (`#d4a65e`), `OrbitalEmerald` (`#2f9b6c`), `OrbitalCrimson` (`#c83c48`),
  and `OrbitalIce` (`#81b6d1`).
- **Default client stylesheet** ([`NanotrasenStylesheet.Palettes.cs`](../../Content.Client/Stylesheets/Stylesheets/NanotrasenStylesheet.Palettes.cs)):
  wires `Primary`, `Secondary`, `Positive`, `Negative`, and `Highlight` to the Orbital
  palettes while preserving the legacy `Palettes.*` definitions for `SystemStylesheet`.
- **Shared surfaces & chrome**:
  - Deep panel backgrounds and borders ([`CommonStylesheet.cs`](../../Content.Client/Stylesheets/CommonStylesheet.cs),
    [`PanelSheetlet.cs`](../../Content.Client/Stylesheets/Sheetlets/PanelSheetlet.cs)) use deep orbital slate
    with crisp `1px` inset borders.
  - Scrollbar grabbers ([`ScrollbarSheetlet.cs`](../../Content.Client/Stylesheets/Sheetlets/ScrollbarSheetlet.cs))
    shift from flat gray to translucent steel and amber hover/drag states.
  - `StripeBack` trims ([`StripeBack.cs`](../../Content.Client/UserInterface/Controls/StripeBack.cs),
    [`StripebackSheetlet.cs`](../../Content.Client/Stylesheets/Sheetlets/StripebackSheetlet.cs)) read a
    stylesheet-driven `edge-color` property.
  - Chat input panels ([`ChatSheetlet.cs`](../../Content.Client/Stylesheets/Sheetlets/Hud/ChatSheetlet.cs))
    gain a deep translucent backdrop and `1px` steel border.
- **Praystation sheetlet** ([`PraystationStyleClass.cs`](../../Content.Client/Stylesheets/PraystationStyleClass.cs),
  [`PraystationSheetlet.cs`](../../Content.Client/Stylesheets/Sheetlets/PraystationSheetlet.cs)):
  auto-loaded via `[CommonSheetlet]` for card containers, status banners, keycap badges,
  and monospace countdowns.

## Screen & HUD improvements

- **In-game HUD hand & repair hint bar**
  ([`HotbarGui.xaml`](../../Content.Client/UserInterface/Systems/Hotbar/Widgets/HotbarGui.xaml),
  [`HotbarGui.xaml.cs`](../../Content.Client/UserInterface/Systems/Hotbar/Widgets/HotbarGui.xaml.cs),
  [`HandsUIController.Hint.cs`](../../Content.Client/UserInterface/Systems/Hands/HandsUIController.Hint.cs)):
  renders the active hand readout alongside a compact monospace keycap badge and amber
  action label when hovering an in-range bulb or empty fixture, highlighting the pill
  border in amber when an interaction is ready.
- **Lobby & character preview**
  ([`LobbyGui.xaml`](../../Content.Client/Lobby/UI/LobbyGui.xaml),
  [`LobbyGui.xaml.cs`](../../Content.Client/Lobby/UI/LobbyGui.xaml.cs),
  [`LobbyCharacterPreviewPanel.xaml`](../../Content.Client/Lobby/UI/LobbyCharacterPreviewPanel.xaml)):
  adds generous panel margins, semantic `JoinStatusPanel` state borders (ready,
  in-progress, closed), primary/destructive CTA emphasis on `ReadyButton` and `LeaveButton`,
  a monospace countdown readout, and a recessed viewport frame around the character preview.
- **Main menu**
  ([`MainMenuControl.xaml`](../../Content.Client/MainMenu/UI/MainMenuControl.xaml),
  [`MainMenuSheetlet.cs`](../../Content.Client/MainMenu/UI/MainMenuSheetlet.cs)):
  frames the connection card with `PraystationMainMenuCard`, wider `360px` column rhythm,
  a divider separating inputs from actions, and clear primary (`DirectConnectButton`) vs.
  destructive (`QuitButton`) button hierarchy.

All existing control names, bindings, localization keys, and `LobbyGui` / `HotbarGui`
public APIs remain preserved.

## Verification

Run the Praystation integration suite from the repository root:

```sh
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj \
  --filter "FullyQualifiedName~Content.IntegrationTests.Tests.Praystation" \
  -m:1 -nr:false -p:UseSharedCompilation=false
```
