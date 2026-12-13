using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static class Native {
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint id, ref FocusInfo info);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder buffer, int count);
    [StructLayout(LayoutKind.Sequential)]
    struct FocusInfo {
        public int size, flags;
        public IntPtr active, focus, capture, menu, move, caret;
        public Rectangle rect;
    }

    public static IntPtr Target() {
        var info = new FocusInfo();
        info.size = Marshal.SizeOf(info);
        if (!GetGUIThreadInfo(0,ref info) || info.active != GetForegroundWindow() || (info.flags & ~1) != 0)
            return IntPtr.Zero;
        return info.focus;
    }

    public static bool Paste(IntPtr target) {
        if (target == IntPtr.Zero || target != Target() || Control.ModifierKeys != Keys.None)
            return false;
        var name = new StringBuilder(256);
        GetClassName(GetForegroundWindow(), name, name.Capacity);
        SendKeys.SendWait(name.ToString() == "CASCADIA_HOSTING_WINDOW_CLASS" ? "^+v" : "^v");
        return true;
    }
}
