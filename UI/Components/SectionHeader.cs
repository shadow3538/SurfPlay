namespace SurfPlay;

public sealed class SectionHeader : Label
{
    public SectionHeader(string text)
    {
        Text = text.ToUpperInvariant();
        FontSize = 11;
        FontAttributes = FontAttributes.Bold;
        CharacterSpacing = 0.8;
        Margin = new Thickness(18, 16, 18, 4);
        Tokens.Themed(this, TextColorProperty, "MutedLight", "MutedDark");
    }
}
