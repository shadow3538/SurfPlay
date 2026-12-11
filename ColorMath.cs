namespace SurfPlay;

static class ColorMath
{
    // WCAG relative luminance (0 = black, 1 = white).
    public static double RelativeLuminance(Color c)
    {
        static double Lin(float v) => v <= 0.03928f ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(c.Red) + 0.7152 * Lin(c.Green) + 0.0722 * Lin(c.Blue);
    }
}
