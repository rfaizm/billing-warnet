using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Warnet.Agent.UI;

// KIOSK MODE ONLY (started with --kiosk by the Windows Service on a customer PC / the Sandbox test).
// Never used in dev mode on the laptop.
// While the lock screen is showing, swallow keys that leave it: Win, Alt+Tab, Alt+Esc, Ctrl+Esc, Alt+F4.
// (Ctrl+Alt+Del cannot be blocked by an app: the hardening script turns off Task Manager / Lock instead.)
public sealed class KioskKeyboard : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int LLKHF_ALTDOWN = 0x20;
    private const int VK_TAB = 0x09, VK_ESCAPE = 0x1B, VK_F4 = 0x73, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_CONTROL = 0x11;

    private readonly Func<bool> _blockNow;
    private readonly HookProc _proc; // keep a reference, or the GC removes the callback
    private readonly IntPtr _hook;

    public KioskKeyboard(Func<bool> blockNow)
    {
        _blockNow = blockNow;
        _proc = OnKey;
        using var module = Process.GetCurrentProcess().MainModule!;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module.ModuleName), 0);
    }

    private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && _blockNow())
        {
            var key = Marshal.PtrToStructure<KeyInfo>(lParam);
            var alt = (key.Flags & LLKHF_ALTDOWN) != 0;
            var ctrl = (GetKeyState(VK_CONTROL) & 0x8000) != 0;
            var block = key.VkCode is VK_LWIN or VK_RWIN
                || (alt && key.VkCode is VK_TAB or VK_ESCAPE or VK_F4)
                || (ctrl && key.VkCode == VK_ESCAPE);
            if (block) return 1;
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInfo
    {
        public int VkCode;
        public int ScanCode;
        public int Flags;
        public int Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetKeyState(int key);
    [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string name);
}
