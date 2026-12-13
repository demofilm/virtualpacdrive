using System.Runtime.InteropServices;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

public class Win32Tests
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private const string OptIn = "VPD_TEST_SENDINPUT";

    /// <summary>
    /// Types real keys with SendInput and checks Windows' own key state. Only F13-F24 are used (keys that do nothing in practically
    /// every program) because the keys go to whatever window is in front; opt in with VPD_TEST_SENDINPUT=1 on a machine with a desktop.
    /// </summary>
    [SkippableFact]
    public void SendInput_presses_and_releases_keys_that_windows_itself_reports_as_down()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable(OptIn) == "1", $"set {OptIn}=1 to run (types F13-F24 into the active window)");
        var sender = new Win32KeySender();

        for (int n = 13; n <= 24; n++)
        {
            int vk = 0x70 + n - 1;
            Assert.True(sender.KeyDown($"F{n}", KeyModifiers.None), $"F{n} down");
            try
            {
                Wait.For($"F{n} reported down", () => IsDown(vk), 1000);
            }
            finally
            {
                Assert.True(sender.KeyUp($"F{n}", KeyModifiers.None), $"F{n} up");
            }

            Wait.For($"F{n} reported up", () => !IsDown(vk), 1000);
        }
    }

    [SkippableFact]
    public void Modifiers_go_down_before_the_key_and_up_after_it()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable(OptIn) == "1", $"set {OptIn}=1 to run (types Ctrl+Shift+Alt+F24 into the active window)");
        var sender = new Win32KeySender();
        const KeyModifiers all = KeyModifiers.Ctrl | KeyModifiers.Shift | KeyModifiers.Alt;

        Assert.True(sender.KeyDown("F24", all));
        try
        {
            Wait.For("key and modifiers down", () => IsDown(0x87) && IsDown(0x11) && IsDown(0x10) && IsDown(0x12), 1000);
        }
        finally
        {
            Assert.True(sender.KeyUp("F24", all));
        }

        Wait.For("everything released", () => !IsDown(0x87) && !IsDown(0x11) && !IsDown(0x10) && !IsDown(0x12), 1000);
    }

    [Fact]
    public void An_unknown_key_is_refused_without_touching_the_keyboard()
    {
        var sender = new Win32KeySender();
        Assert.False(sender.KeyDown("Banana", KeyModifiers.None));
        Assert.False(sender.KeyUp("", KeyModifiers.None));
    }

    [SkippableFact]
    public void The_active_window_can_be_looked_at()
    {
        var info = Win32.GetForeground();
        Skip.If(info is null, "no active window in this session (no desktop)");
        Assert.NotEqual(IntPtr.Zero, info!.Handle);
        Assert.True(info.ProcessId > 0);
        Assert.False(string.IsNullOrEmpty(info.ProcessName));
    }

    [Fact]
    public void Elevation_of_this_program_and_of_others_can_be_read()
    {
        _ = Win32.IsSelfElevated();
        Assert.False(Win32.IsProcessElevated(0x7FFFFFF0), "a process that does not exist is not elevated");
    }
}
