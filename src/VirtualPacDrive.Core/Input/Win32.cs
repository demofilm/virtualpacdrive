using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Input;

/// <summary>Types a key on the keyboard (or pretends to, in the tests).</summary>
public interface IKeySender
{
    /// <summary>Presses the key (and its modifiers) and holds it. False when the key is unknown or Windows refused.</summary>
    bool KeyDown(string key, KeyModifiers modifiers);

    /// <summary>Lets go of the key and its modifiers.</summary>
    bool KeyUp(string key, KeyModifiers modifiers);
}

/// <summary>The window that has the keyboard focus.</summary>
public sealed record ForegroundInfo(IntPtr Handle, string Title, string ProcessName, int ProcessId, bool IsElevated)
{
    /// <summary>Does the window or program name contain one of the texts (separated by ';')?</summary>
    public bool MatchesAny(string? texts)
    {
        var parts = (texts ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Any(p => ProcessName.Contains(p, StringComparison.OrdinalIgnoreCase)
                              || Title.Contains(p, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Everything that talks to user32 / kernel32 about keyboards and windows.</summary>
public static class Win32
{
    public static ForegroundInfo? GetForeground()
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return null;
            }

            var title = new StringBuilder(512);
            GetWindowTextW(hwnd, title, title.Capacity);
            GetWindowThreadProcessId(hwnd, out uint pid);

            string name = "";
            bool elevated = false;
            try
            {
                using var process = Process.GetProcessById((int)pid);
                name = process.ProcessName;
            }
            catch (Exception)
            {
                // The process is gone or not ours to look at.
            }

            elevated = IsProcessElevated((int)pid);
            return new ForegroundInfo(hwnd, title.ToString(), name, (int)pid, elevated);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Does this program run "as administrator"? (A normal program cannot type into one: Windows blocks it silently.)</summary>
    public static bool IsProcessElevated(int pid)
    {
        IntPtr process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)pid);
        if (process == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (!OpenProcessToken(process, 0x0008 /* TOKEN_QUERY */, out IntPtr token))
            {
                return false;
            }

            try
            {
                int size = sizeof(int);
                IntPtr buffer = Marshal.AllocHGlobal(size);
                try
                {
                    return GetTokenInformation(token, 20 /* TokenElevation */, buffer, (uint)size, out _) && Marshal.ReadInt32(buffer) != 0;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    public static bool IsSelfElevated() => IsProcessElevated(Environment.ProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, uint length, out uint returned);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}

/// <summary>
/// Types keys with SendInput, as scan codes: that is what a real keyboard produces, so programs that read
/// WM_KEYDOWN (MSME, MFME) and programs that read the scan code directly both see it.
/// </summary>
public sealed class Win32KeySender : IKeySender
{
    private const uint InputKeyboard = 1;
    private const uint KeyEventExtended = 0x0001;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventScanCode = 0x0008;
    private const uint MapVkToVscEx = 4;

    public bool KeyDown(string key, KeyModifiers modifiers)
    {
        if (!KeyTable.TryGetVirtualKey(key, out ushort vk))
        {
            return false;
        }

        var inputs = new List<INPUT>();
        foreach (ushort modifier in Modifiers(modifiers))
        {
            inputs.Add(Make(modifier, up: false));
        }

        inputs.Add(Make(vk, up: false));
        return Send(inputs);
    }

    public bool KeyUp(string key, KeyModifiers modifiers)
    {
        if (!KeyTable.TryGetVirtualKey(key, out ushort vk))
        {
            return false;
        }

        var inputs = new List<INPUT> { Make(vk, up: true) };
        foreach (ushort modifier in Modifiers(modifiers).Reverse())
        {
            inputs.Add(Make(modifier, up: true));
        }

        return Send(inputs);
    }

    private static IEnumerable<ushort> Modifiers(KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Ctrl))
        {
            yield return 0xA2;
        }

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            yield return 0xA4;
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            yield return 0xA0;
        }
    }

    private static INPUT Make(ushort vk, bool up)
    {
        uint scan = MapVirtualKeyW(vk, MapVkToVscEx);
        uint flags = KeyEventScanCode | (up ? KeyEventKeyUp : 0);
        if ((scan & 0xFF00) == 0xE000 || KeyTable.IsExtended(vk))
        {
            flags |= KeyEventExtended;
        }

        return new INPUT
        {
            type = InputKeyboard,
            u = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = (ushort)(scan & 0xFF), dwFlags = flags } },
        };
    }

    private static bool Send(List<INPUT> inputs)
    {
        var array = inputs.ToArray();
        uint sent = SendInput((uint)array.Length, array, Marshal.SizeOf<INPUT>());
        if (sent != array.Length)
        {
            Log.Warn($"SendInput delivered {sent} of {array.Length} events (error {Marshal.GetLastWin32Error()}); " +
                     "the program in front may be running as administrator.");
            return false;
        }

        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT mi;

        [FieldOffset(0)]
        public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint code, uint mapType);
}
