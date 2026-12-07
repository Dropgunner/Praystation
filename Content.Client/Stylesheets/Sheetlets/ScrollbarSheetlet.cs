using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using static Content.Client.Stylesheets.StylesheetHelpers;

namespace Content.Client.Stylesheets.Sheetlets;

[CommonSheetlet]
public sealed class ScrollbarSheetlet : Sheetlet<PalettedStylesheet>
{
    public const int DefaultGrabberSize = 10;

    public override StyleRule[] GetRules(PalettedStylesheet sheet, object config)
    {
        const int grabberThickness = 8;
        var normalColor = sheet.PrimaryPalette.Element.WithAlpha(0.45f);
        var hoverColor = sheet.PrimaryPalette.HoveredElement.WithAlpha(0.70f);
        var grabbedColor = sheet.HighlightPalette.Base.WithAlpha(0.85f);

        var vScrollBarGrabberNormal = new StyleBoxFlat
        {
            BackgroundColor = normalColor,
            ContentMarginLeftOverride = grabberThickness,
            ContentMarginTopOverride = grabberThickness,
        };
        var vScrollBarGrabberHover = new StyleBoxFlat
        {
            BackgroundColor = hoverColor,
            ContentMarginLeftOverride = grabberThickness,
            ContentMarginTopOverride = grabberThickness,
        };

        var vScrollBarGrabberGrabbed = new StyleBoxFlat
        {
            BackgroundColor = grabbedColor,
            ContentMarginLeftOverride = grabberThickness,
            ContentMarginTopOverride = grabberThickness,
        };

        var hScrollBarGrabberNormal = new StyleBoxFlat
        {
            BackgroundColor = normalColor,
            ContentMarginTopOverride = grabberThickness,
        };

        var hScrollBarGrabberHover = new StyleBoxFlat
        {
            BackgroundColor = hoverColor,
            ContentMarginTopOverride = grabberThickness,
        };

        var hScrollBarGrabberGrabbed = new StyleBoxFlat
        {
            BackgroundColor = grabbedColor,
            ContentMarginTopOverride = grabberThickness,
        };

        return
        [
            E<VScrollBar>().Prop(ScrollBar.StylePropertyGrabber, vScrollBarGrabberNormal),
            E<VScrollBar>().PseudoHovered().Prop(ScrollBar.StylePropertyGrabber, vScrollBarGrabberHover),
            E<VScrollBar>().PseudoPressed().Prop(ScrollBar.StylePropertyGrabber, vScrollBarGrabberGrabbed),
            E<HScrollBar>().Prop(ScrollBar.StylePropertyGrabber, hScrollBarGrabberNormal),
            E<HScrollBar>().PseudoHovered().Prop(ScrollBar.StylePropertyGrabber, hScrollBarGrabberHover),
            E<HScrollBar>().PseudoPressed().Prop(ScrollBar.StylePropertyGrabber, hScrollBarGrabberGrabbed),
        ];
    }
}
