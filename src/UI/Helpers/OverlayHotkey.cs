using System.Runtime.InteropServices;

namespace SlimMonitor.src.UI.Helpers;

internal sealed class OverlayHotkey
{
    internal static readonly Keys[] Modifiers = [Keys.None, Keys.Control, Keys.Alt, Keys.Shift,
        Keys.Control | Keys.Shift, Keys.Control | Keys.Alt, Keys.Alt | Keys.Shift, Keys.Control | Keys.Alt | Keys.Shift];
    internal static readonly Keys[] Buttons = [
        // Windows 为调试器保留 F12。
        .. Enumerable.Range((int)Keys.F1, 11).Select(k => (Keys)k),
        .. Enumerable.Range((int)Keys.A, 26).Select(k => (Keys)k),
        .. Enumerable.Range((int)Keys.D0, 10).Select(k => (Keys)k),
        Keys.Insert, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown, Keys.Pause, Keys.Scroll
    ];

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);

    private Keys _keys;
    private int _id = 1;
    private nint _window;

    internal bool Matches(nint id) => _keys != Keys.None && id == _id;

    internal bool TrySet(nint window, Keys keys)
    {
        if (keys == Keys.None) { Release(); return true; }
        if (keys == _keys && window == _window) return true;
        var mods = keys & Keys.Modifiers;
        var key = keys & Keys.KeyCode;
        if (mods == Keys.None || !Modifiers.Contains(mods) || !Buttons.Contains(key)) return false;
        uint flags = 0x4000; // MOD_NOREPEAT
        if ((mods & Keys.Alt) != 0) flags |= 1;
        if ((mods & Keys.Control) != 0) flags |= 2;
        if ((mods & Keys.Shift) != 0) flags |= 4;
        // 先尝试新组合，冲突时保留原快捷键。
        int next = 3 - _id;
        if (!RegisterHotKey(window, next, flags, (uint)key)) return false;
        Release();
        (_window, _id, _keys) = (window, next, keys);
        return true;
    }

    internal void Release()
    {
        if (_keys != Keys.None) UnregisterHotKey(_window, _id);
        _keys = Keys.None;
    }
}
