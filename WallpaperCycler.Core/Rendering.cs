namespace WallpaperCycler.Core;

public readonly record struct Placement(double X, double Y, double Width, double Height);

public static class Rendering
{
    public static bool UseDarkText(byte red, byte green, byte blue)
    {
        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        double luminance = 0.2126 * Linear(red) + 0.7152 * Linear(green) + 0.0722 * Linear(blue);
        return luminance > Math.Sqrt(0.0525) - 0.05;
    }

    public static Placement Place(Position position, int imageWidth, int imageHeight, int width, int height)
    {
        double xScale = (double)width / imageWidth;
        double yScale = (double)height / imageHeight;
        double scale = position switch
        {
            Position.Fit => Math.Min(xScale, yScale),
            Position.Fill => Math.Max(xScale, yScale),
            Position.FullHeight => yScale,
            Position.FullWidth => xScale,
            _ => 1
        };
        if (position == Position.Stretch)
            return new(0, 0, width, height);

        double scaledWidth = imageWidth * scale;
        double scaledHeight = imageHeight * scale;
        return new((width - scaledWidth) / 2, (height - scaledHeight) / 2, scaledWidth, scaledHeight);
    }

    public static IReadOnlyList<string> Targets(IReadOnlyList<string> displays, string? requested,
        bool individual, bool independent, bool primarySpans)
    {
        if (individual && primarySpans && displays.Count > 0)
            return [displays[0]];
        if (individual && independent && requested is not null)
            return [requested];
        return displays;
    }
}
