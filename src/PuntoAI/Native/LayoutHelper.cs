using PuntoAI.Core.Layout;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Native;

internal static class LayoutHelper
{
    private const int LangRussian = 0x19;
    private const int LangEnglish = 0x09;

    public static IntPtr GetCurrentHkl()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return IntPtr.Zero;
        uint tid = GetWindowThreadProcessId(hwnd, out _);
        return GetKeyboardLayout(tid);
    }

    public static LayoutKind GetCurrent()
    {
        var hkl = GetCurrentHkl();
        if (hkl == IntPtr.Zero) return LayoutKind.Other;
        int primary = (int)((long)hkl & 0x3FF);
        return primary switch
        {
            LangRussian => LayoutKind.Russian,
            LangEnglish => LayoutKind.English,
            _ => LayoutKind.Other,
        };
    }

    /// <summary>Просит активное окно переключить раскладку (аналог WM_INPUTLANGCHANGEREQUEST).</summary>
    public static void Switch(LayoutKind target)
    {
        if (target == LayoutKind.Other) return;
        int primary = target == LayoutKind.Russian ? LangRussian : LangEnglish;
        int n = GetKeyboardLayoutList(0, null);
        if (n <= 0) return;
        var list = new IntPtr[n];
        GetKeyboardLayoutList(n, list);
        foreach (var hkl in list)
        {
            if (((long)hkl & 0x3FF) != primary) continue;
            PostMessage(GetForegroundWindow(), WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
            return;
        }
    }
}
