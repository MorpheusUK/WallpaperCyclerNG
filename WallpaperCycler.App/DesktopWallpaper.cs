using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using WallpaperCycler.Core;

namespace WallpaperCycler.App;

internal sealed record Display(string Id, int Width, int Height, bool Primary);

internal sealed class DesktopWallpaper(string cache)
{
    private readonly IDesktopWallpaper desktop = (IDesktopWallpaper)new WallpaperCom();
    private readonly DesktopIconColour iconColour = new();

    public void RestoreIconColour() => iconColour.Restore();

    public Display[] Displays()
    {
        var result = new List<Display>();
        for (uint i = 0; i < desktop.GetMonitorDevicePathCount(); i++)
        {
            string id = desktop.GetMonitorDevicePathAt(i);
            desktop.GetMonitorRECT(id, out var bounds);
            result.Add(new(id, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top,
                bounds.Left == 0 && bounds.Top == 0));
        }
        return result.OrderByDescending(display => display.Primary).ToArray();
    }

    public void Apply(Display[] displays, IReadOnlyDictionary<string, string> paths, Settings settings)
    {
        if (displays.Length == 0)
            throw new InvalidOperationException("Windows reported no wallpaper displays.");

        var defaultBackground = ColorTranslator.FromHtml(settings.Background);
        var primary = displays[0];
        paths.TryGetValue(primary.Id, out string? primaryPath);
        string? desktopPath = primaryPath ?? paths.Values.FirstOrDefault();
        var samples = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
        Color Sample(string path)
        {
            if (!samples.TryGetValue(path, out var colour))
            {
                using var image = LoadOriented(path, settings.Image(path));
                samples[path] = colour = SampleColour(image, defaultBackground);
            }
            return colour;
        }
        var backgrounds = paths.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(path => path,
            path => settings.EffectiveBackgroundColour(path) is { } colour ? ColorTranslator.FromHtml(colour) : Sample(path),
            StringComparer.OrdinalIgnoreCase);
        var background = desktopPath is null ? defaultBackground : backgrounds[desktopPath];
        Color? desktopText = null;
        if (desktopPath is not null)
        {
            if (settings.EffectiveIconTextColour(desktopPath) is { } colour)
                desktopText = ColorTranslator.FromHtml(colour);
            else if (settings.UsesAutomaticIconText(desktopPath))
            {
                var sample = Sample(desktopPath);
                desktopText = Rendering.UseDarkText(sample.R, sample.G, sample.B) ? Color.Black : Color.White;
            }
        }
        if (primaryPath is not null &&
            settings.EffectivePosition(primaryPath) == Position.Span)
        {
            using var image = LoadOriented(primaryPath, settings.Image(primaryPath));
            string output = SaveBitmap(image, "span");
            desktop.SetBackgroundColor((uint)ColorTranslator.ToWin32(background));
            desktop.SetPosition(5);
            desktop.SetWallpaper(null, output);
            ApplyIconColour(desktopText);
            Prune([output]);
            return;
        }

        var outputs = new List<(Display Display, string Path)>();
        bool native = paths.Count > 0 && paths.Values.Select(settings.EffectivePosition).Distinct().Count() == 1;
        var nativePosition = native ? settings.EffectivePosition(paths.Values.First()) : Position.Center;
        // Render Tile at the monitor's pixel dimensions so Windows does not scale the source tile.
        native &= nativePosition is >= Position.Center and <= Position.Fill && nativePosition != Position.Tile &&
            backgrounds.Values.Select(colour => colour.ToArgb()).Distinct().Count() == 1;
        foreach (var display in displays)
        {
            if (!paths.TryGetValue(display.Id, out string? path))
                continue;
            using var image = LoadOriented(path, settings.Image(path));
            if (native)
            {
                outputs.Add((display, SaveBitmap(image, "native")));
                continue;
            }
            using var canvas = new Bitmap(display.Width, display.Height);
            using var graphics = Graphics.FromImage(canvas);
            graphics.Clear(backgrounds[path]);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var position = settings.EffectivePosition(path);
            if (position == Position.Tile)
            {
                DrawTiles(graphics, image, display.Width, display.Height);
            }
            else
            {
                var area = Rendering.Place(position == Position.Span ? Position.Fill : position,
                    image.Width, image.Height, display.Width, display.Height);
                graphics.DrawImage(image, new RectangleF((float)area.X, (float)area.Y,
                    (float)area.Width, (float)area.Height));
            }
            outputs.Add((display, SaveBitmap(canvas, "display")));
        }
        desktop.SetBackgroundColor((uint)ColorTranslator.ToWin32(background));
        foreach (var output in outputs)
            desktop.SetWallpaper(output.Display.Id, output.Path);
        desktop.SetPosition(native ? (int)nativePosition : (int)Position.Center);
        ApplyIconColour(desktopText);
        Prune(outputs.Select(output => output.Path));
    }

    internal static void DrawTiles(Graphics graphics, Image image, int width, int height)
    {
        using var brush = new TextureBrush(image, WrapMode.Tile);
        graphics.FillRectangle(brush, 0, 0, width, height);
    }

    private void ApplyIconColour(Color? colour)
    {
        if (colour is { } value)
            iconColour.Set(value);
        else
            iconColour.Restore();
    }

    private static Color SampleColour(Image image, Color background)
    {
        using var sample = new Bitmap(16, 16);
        using (var graphics = Graphics.FromImage(sample))
        {
            graphics.Clear(background);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(image, 0, 0, 16, 16);
        }
        int red = 0, green = 0, blue = 0;
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        {
            var colour = sample.GetPixel(x, y);
            red += colour.R;
            green += colour.G;
            blue += colour.B;
        }
        return Color.FromArgb(red / 256, green / 256, blue / 256);
    }

    private string SaveBitmap(Image image, string prefix)
    {
        var path = Path.Combine(cache, $"{prefix}-{Guid.NewGuid():N}.bmp");
        image.Save(path, ImageFormat.Bmp);
        return path;
    }

    private void Prune(IEnumerable<string> current)
    {
        var keep = current.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(cache, "*.bmp"))
        {
            if (keep.Contains(path))
                continue;
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static Image LoadOriented(string path, ImageRule rule)
    {
        var image = Image.FromFile(path);
        try
        {
            if (rule.Exif)
            {
                image.RotateFlip(ExifOrientation(image) switch
                {
                    2 => RotateFlipType.RotateNoneFlipX,
                    3 => RotateFlipType.Rotate180FlipNone,
                    4 => RotateFlipType.Rotate180FlipX,
                    5 => RotateFlipType.Rotate90FlipX,
                    6 => RotateFlipType.Rotate90FlipNone,
                    7 => RotateFlipType.Rotate270FlipX,
                    8 => RotateFlipType.Rotate270FlipNone,
                    _ => RotateFlipType.RotateNoneFlipNone
                });
            }
            image.RotateFlip((RotateFlipType)rule.QuarterTurns);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    public static int? ExifOrientation(Image image) =>
        image.PropertyIdList.Contains(0x0112) && image.GetPropertyItem(0x0112)?.Value is { Length: >= 2 } value
            ? BitConverter.ToUInt16(value)
            : null;

    [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
    private class WallpaperCom { }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint monitorIndex);
        uint GetMonitorDevicePathCount();
        void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId, out Bounds bounds);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(int position);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }
}
