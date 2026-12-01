using System.Runtime.InteropServices;
using System.Windows.Input;

namespace XuruVoipClient.Services;

/// <summary>
/// Global low-level keyboard hook for PTT key detection (works even when the app is not focused).
/// </summary>
public sealed class GlobalKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    /// <summary>KBDLLHOOKSTRUCT.flags bit set when the event was injected (SendInput, keybd_event).</summary>
    internal const int LLKHF_INJECTED = 0x10;

    /// <summary>Byte offset of KBDLLHOOKSTRUCT.flags (after vkCode and scanCode).</summary>
    private const int FlagsOffset = 8;

    /// <summary>Byte offset of KBDLLHOOKSTRUCT.dwExtraInfo (after vkCode, scanCode, flags and time).</summary>
    private const int ExtraInfoOffset = 16;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn,
        IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    private IntPtr _hookId = IntPtr.Zero;
    private readonly LowLevelKeyboardProc _proc;
    private readonly KeyEventFilter _filter = new();

    public event Action<Key, bool>? KeyEvent; // (key, isDown)
    public Key PttKey { get; set; } = Key.CapsLock;

    public bool MockCtrlPressed { get; set; }
    public bool MockAltPressed { get; set; }
    public bool MockShiftPressed { get; set; }

    /// <summary>
    /// When true, synthetic key events (LLKHF_INJECTED) sent by other software are ignored. Off by default
    /// because macro and joystick tools (AutoHotkey, Joystick Gremlin, VoiceAttack) commonly send push-to-talk
    /// this way. Keys sent by this app are always ignored.
    /// </summary>
    public bool IgnoreInjectedKeys
    {
        get => _filter.IgnoreInjected;
        set => _filter.IgnoreInjected = value;
    }

    public bool IsInstalled => _hookId != IntPtr.Zero;

    public void SimulateKeyEvent(Key key, bool isDown)
    {
        KeyEvent?.Invoke(key, isDown);
    }

    public GlobalKeyHook()
    {
        _proc = HookCallback;
    }

    /// <summary>Installs the hook. Returns false (and logs the Win32 error) when installation fails.</summary>
    public bool Install()
    {
        if (_hookId != IntPtr.Zero)
        {
            // Installing twice would leak the first hook and deliver every key event twice.
            return true;
        }

        using var currentProcess = System.Diagnostics.Process.GetCurrentProcess();
        var module = currentProcess.MainModule!;
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc,
            GetModuleHandle(module.ModuleName!), 0);
        if (_hookId == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            LogService.Error($"Failed to install the global keyboard hook (Win32 error {error}). Hotkeys and push-to-talk will not work.");
            return false;
        }
        _filter.Reset();
        return true;
    }

    public void Uninstall()
    {
        if (_hookId != IntPtr.Zero)
        {
            if (!UnhookWindowsHookEx(_hookId))
            {
                LogService.Error($"Failed to remove the global keyboard hook (Win32 error {Marshal.GetLastWin32Error()}).");
            }
            _hookId = IntPtr.Zero;
            _filter.Reset();
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // Keep this callback minimal: Windows removes a low-level hook whose callback takes too long.
        if (nCode >= 0)
        {
            int vkCode = Marshal.ReadInt32(lParam);
            int flags = Marshal.ReadInt32(lParam, FlagsOffset);
            bool isDown = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;
            bool isUp = wParam == WM_KEYUP || wParam == WM_SYSKEYUP;

            bool injected = (flags & LLKHF_INJECTED) != 0;
            bool fromSelf = injected && Marshal.ReadIntPtr(lParam, ExtraInfoOffset) == (IntPtr)InputSimulator.InjectionMarker;

            if ((isDown || isUp) && _filter.ShouldForward(vkCode, isDown, injected, fromSelf))
            {
                var key = KeyInterop.KeyFromVirtualKey(vkCode);
                try
                {
                    KeyEvent?.Invoke(key, isDown);
                }
                catch (Exception ex)
                {
                    LogService.Error("Hotkey handler failed", ex);
                }
            }
        }
        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose() => Uninstall();
}

/// <summary>
/// Decides which raw keyboard events reach the hotkey handlers: drops auto-repeat key-downs (a held key
/// repeats WM_KEYDOWN, which would toggle actions in a loop), events sent by this app and, optionally,
/// injected events from other software.
/// </summary>
internal sealed class KeyEventFilter
{
    private readonly HashSet<int> _keysDown = new();

    public bool IgnoreInjected { get; set; }

    /// <summary>Returns true when the event must be forwarded to the hotkey handlers.</summary>
    public bool ShouldForward(int vkCode, bool isDown, bool injected, bool fromSelf = false)
    {
        if (fromSelf || (injected && IgnoreInjected))
        {
            return false;
        }

        if (isDown)
        {
            // Only the first key-down of a press is forwarded; auto-repeats are dropped.
            return _keysDown.Add(vkCode);
        }

        // Key-ups are always forwarded so a held PTT is always released.
        _keysDown.Remove(vkCode);
        return true;
    }

    public void Reset() => _keysDown.Clear();
}
