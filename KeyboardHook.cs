using System.Runtime.InteropServices;

namespace GlossUI;

/// <summary>Low-level keyboard hook that only reports Caps/Num/Scroll Lock key-downs (no auto-repeat).</summary>
internal sealed class KeyboardHook : IDisposable
{
    private readonly Native.HookProc _proc;   // keep a reference so the delegate is never collected
    private IntPtr _hook;
    private readonly HashSet<int> _down = new();

    public event Action<int>? LockKeyPressed;
    public bool Installed => _hook != IntPtr.Zero;

    public KeyboardHook()
    {
        _proc = Callback;
        _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int vk = Marshal.ReadInt32(lParam); // KBDLLHOOKSTRUCT.vkCode
            if (vk == Native.VK_CAPITAL || vk == Native.VK_NUMLOCK || vk == Native.VK_SCROLL)
            {
                int msg = (int)wParam;
                if (msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN)
                {
                    if (_down.Add(vk)) LockKeyPressed?.Invoke(vk);
                }
                else if (msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP)
                {
                    _down.Remove(vk);
                }
            }
        }
        return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
    }
}
