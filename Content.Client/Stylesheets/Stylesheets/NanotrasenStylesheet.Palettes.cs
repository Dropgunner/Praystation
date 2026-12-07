using Content.Client.Stylesheets.Palette;

namespace Content.Client.Stylesheets.Stylesheets;

public partial class NanotrasenStylesheet
{
    public override ColorPalette PrimaryPalette => Palettes.OrbitalSteel;
    public override ColorPalette SecondaryPalette => Palettes.OrbitalSlate;
    public override ColorPalette PositivePalette => Palettes.OrbitalEmerald;
    public override ColorPalette NegativePalette => Palettes.OrbitalCrimson;
    public override ColorPalette HighlightPalette => Palettes.OrbitalAmber;
}
