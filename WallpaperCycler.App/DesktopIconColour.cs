using System.Drawing;
using System.Runtime.InteropServices;

namespace WallpaperCycler.App;

internal sealed class DesktopIconColour
{
    private const uint GetTextColour = 0x1023;
    private const uint SetTextColour = 0x1024;
    private nint target;
    private nuint original;
    private nuint applied;

    public void Set(Color colour)
    {
        nint list = 0;
        EnumWindows((window, _) =>
        {
            nint view = FindWindowEx(window, 0, "SHELLDLL_DefView", null);
            if (view != 0)
                list = FindWindowEx(view, 0, "SysListView32", null);
            return list == 0;
        }, 0);
        if (list == 0 || !Send(list, GetTextColour, 0, out nuint current))
            return;
        if (list != target || current != applied)
        {
            Restore();
            original = current;
        }
        nuint value = (uint)ColorTranslator.ToWin32(colour);
        if (Send(list, SetTextColour, value, out nuint result) && result != 0)
        {
            target = list;
            applied = value;
            InvalidateRect(list, 0, true);
        }
    }

    public void Restore()
    {
        if (target != 0 && Send(target, GetTextColour, 0, out nuint current) && current == applied)
        {
            Send(target, SetTextColour, original, out _);
            InvalidateRect(target, 0, true);
        }
        target = 0;
    }

    private static bool Send(nint window, uint message, nuint value, out nuint result) =>
        SendMessageTimeout(window, message, 0, value, 2, 100, out result) != 0;

    private delegate bool WindowCallback(nint window, nint data);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint window, uint message, nuint wParam, nuint lParam,
        uint flags, uint timeout, out nuint result);
    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(nint window, nint rectangle, bool erase);
}
