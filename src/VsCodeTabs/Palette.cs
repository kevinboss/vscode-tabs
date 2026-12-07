namespace VsCodeTabs;

internal readonly record struct Palette(
    Color Background,
    Color Foreground,
    Color Edge,
    Color ActiveBorder,
    Color HoverBackground,
    Color ButtonHover,
    Color HoverButton,
    Color ActiveText,
    Color InactiveText,
    Color DetailText,
    Color Separator,
    Color Shimmer,
    Color CardBackground,
    Color CardBorder,
    Color CardText)
{
    const int MinBorderDistance = 24;
    const int MinEdgeDistance = 80;
    const int MaxEdgeDistance = 200;

    public static Palette From(Color background, Color foreground, Color edge, ThemeHints hints)
    {
        var ink = background.GetBrightness() < 0.5f ? Color.White : Color.Black;
        var towardInk = !edge.IsEmpty && Distance(edge, ink) < Distance(background, ink);
        var surface = towardInk && Distance(edge, background) is >= MinEdgeDistance and <= MaxEdgeDistance
            ? edge
            : Color.Empty;
        var border = towardInk && Distance(edge, background) is >= MinBorderDistance and <= MaxEdgeDistance
            ? edge
            : Blend(background, ink, 0.16f);
        Color Fill(float toEdge, float toInk) => surface.IsEmpty ? Blend(background, ink, toInk) : Blend(background, surface, toEdge);
        Color Text(float toForeground, float toInk) => foreground.IsEmpty ? Blend(background, ink, toInk) : Blend(background, foreground, toForeground);
        var hoverFill = hints.TabHover.IsEmpty ? Fill(0.25f, 0.05f) : Over(background, hints.TabHover);
        var card = hints.Card.IsEmpty ? Blend(background, ink, 0.07f) : hints.Card;
        var cardFill = Blend(background, Color.FromArgb(255, card), card.A / 255f * hints.EffectiveGlass / 100f);
        var cardText = hints.CardText.IsEmpty ? Text(1.00f, 0.92f) : Over(cardFill, hints.CardText);
        var cardBorder = hints.CardBorder.IsEmpty ? Blend(cardFill, cardText, 0.2f) : Over(cardFill, hints.CardBorder);
        return new Palette(
            background,
            foreground,
            edge,
            border,
            hoverFill,
            Blend(background, ink, 0.16f),
            Blend(hoverFill, ink, 0.12f),
            Text(1.00f, 0.92f),
            Text(0.78f, 0.55f),
            Text(0.55f, 0.40f),
            Fill(0.20f, 0.08f),
            Blend(background, ink, 0.10f),
            cardFill,
            cardBorder,
            cardText);
    }

    static Color Over(Color under, Color over) => Blend(under, Color.FromArgb(255, over), over.A / 255f);

    static int Distance(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

    static Color Blend(Color from, Color to, float amount) => Color.FromArgb(
        (int)Math.Round(from.R + (to.R - from.R) * amount),
        (int)Math.Round(from.G + (to.G - from.G) * amount),
        (int)Math.Round(from.B + (to.B - from.B) * amount));
}
