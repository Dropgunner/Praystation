namespace Content.Client.Stylesheets.Palette;

/// <summary>
///     Stores all style palettes in one accessible location
/// </summary>
/// <remarks>
///     Technically not limited to only colors, can store like, standard padding amounts, and font sizes, maybe?
/// </remarks>
public static class Palettes
{
    // muted tones
    public static readonly ColorPalette Navy = ColorPalette.FromHexBase("#4f5376", lightnessShift: 0.05f, chromaShift: 0.0045f);
    public static readonly ColorPalette Cyan = ColorPalette.FromHexBase("#42586a", lightnessShift: 0.05f, chromaShift: 0.0045f);
    public static readonly ColorPalette Slate = ColorPalette.FromHexBase("#545562");
    public static readonly ColorPalette Neutral = ColorPalette.FromHexBase("#555555");

    // status tones
    public static readonly ColorPalette Red = ColorPalette.FromHexBase("#b62124", chromaShift: 0.02f);
    public static readonly ColorPalette Amber = ColorPalette.FromHexBase("#c18e36");
    public static readonly ColorPalette Green = ColorPalette.FromHexBase("#3c854a");
    public static readonly StatusPalette Status = new([Red.Base, Amber.Base, Green.Base]);

    // highlight tones
    public static readonly ColorPalette Gold = ColorPalette.FromHexBase("#a88b5e");
    public static readonly ColorPalette Maroon = ColorPalette.FromHexBase("#9b2236");

    // Intended to be used with `ModulateSelf` to darken / lighten something
    public static readonly ColorPalette AlphaModulate = ColorPalette.FromHexBase("#ffffff");

    // Praystation Orbital Telemetry palettes
    public static readonly ColorPalette OrbitalSteel = ColorPalette.FromHexBase("#3a739c", lightnessShift: 0.055f, chromaShift: 0.008f);
    public static readonly ColorPalette OrbitalSlate = ColorPalette.FromHexBase("#455b73", lightnessShift: 0.055f, chromaShift: 0.005f, background: Color.FromHex("#101b27"));
    public static readonly ColorPalette OrbitalAmber = ColorPalette.FromHexBase("#d4a65e", lightnessShift: 0.05f, chromaShift: 0.01f);
    public static readonly ColorPalette OrbitalEmerald = ColorPalette.FromHexBase("#2f9b6c", lightnessShift: 0.05f, chromaShift: 0.01f);
    public static readonly ColorPalette OrbitalCrimson = ColorPalette.FromHexBase("#c83c48", lightnessShift: 0.05f, chromaShift: 0.015f);
    public static readonly ColorPalette OrbitalIce = ColorPalette.FromHexBase("#81b6d1", lightnessShift: 0.05f, chromaShift: 0.008f);

}
