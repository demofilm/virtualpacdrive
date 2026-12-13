using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using VirtualPacDrive.Core.Mfme;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

/// <summary>Calls the replacement DLL the way Ultimarc's own C# wrapper (PacDriveSDK\C#\PacDrive.cs) does: DllImport, StdCall, BOOL.</summary>
internal static class SdkStyleWrapper
{
    static SdkStyleWrapper()
    {
        NativeLibrary.SetDllImportResolver(typeof(SdkStyleWrapper).Assembly, (name, _, _) =>
            name == "PacDrive64.dll" && RepoPaths.Dll64 is { } path ? NativeLibrary.Load(path) : IntPtr.Zero);
    }

    public static bool Available => RepoPaths.Dll64 is not null && Environment.Is64BitProcess;

    [DllImport("PacDrive64.dll", EntryPoint = "PacInitialize", CallingConvention = CallingConvention.StdCall)]
    public static extern int PacInitialize();

    [DllImport("PacDrive64.dll", EntryPoint = "PacShutdown", CallingConvention = CallingConvention.StdCall)]
    public static extern void PacShutdown();

    [DllImport("PacDrive64.dll", EntryPoint = "PacSetLEDStates", CallingConvention = CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PacSetLEDStates(int id, ushort data);

    [DllImport("PacDrive64.dll", EntryPoint = "PacSetLEDState", CallingConvention = CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PacSetLEDState(int id, int port, [MarshalAs(UnmanagedType.Bool)] bool state);

    [DllImport("PacDrive64.dll", EntryPoint = "PacGetDeviceType", CallingConvention = CallingConvention.StdCall)]
    public static extern int PacGetDeviceType(int id);

    [DllImport("PacDrive64.dll", EntryPoint = "PacGetVendorId", CallingConvention = CallingConvention.StdCall)]
    public static extern int PacGetVendorId(int id);

    [DllImport("PacDrive64.dll", EntryPoint = "PacGetProductId", CallingConvention = CallingConvention.StdCall)]
    public static extern int PacGetProductId(int id);

    [DllImport("PacDrive64.dll", EntryPoint = "Pac64SetLEDStates", CallingConvention = CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool Pac64SetLEDStates(int id, int group, byte data);
}

/// <summary>The PE file reader and the installer of the replacement DLL, on the DLLs the build made.</summary>
public class ShimFileTests
{
    [SkippableFact]
    public void Pe_reader_tells_64_from_32_bit_and_lists_the_exports()
    {
        Skip.If(RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "build the shim first (shim\\build.ps1)");

        var x64 = PeInfo.TryRead(RepoPaths.Dll64!)!;
        var x86 = PeInfo.TryRead(RepoPaths.Dll32!)!;

        Assert.True(x64.Is64Bit && x64.IsDll);
        Assert.True(x86.Is32Bit && x86.IsDll);
        Assert.Equal("64-bit", x64.Bits);
        Assert.Equal("32-bit", x86.Bits);

        string[] sdkNames =
        [
            "PacSetCallbacks", "PacInitialize", "PacShutdown", "PacSetLEDState", "PacSetLEDStates",
            "Pac64SetLEDStates", "Pac64SetLEDState", "Pac64SetLEDStatesRandom", "Pac64SetLEDIntensities", "Pac64SetLEDIntensity",
            "Pac64SetLEDFadeTime", "Pac64SetLEDFlashSpeeds", "Pac64SetLEDFlashSpeed", "Pac64StartScriptRecording", "Pac64StopScriptRecording",
            "Pac64SetScriptStepDelay", "Pac64RunScript", "Pac64ClearFlash", "Pac64GetFlashState",
            "PacGetDeviceCount", "PacGetDeviceType", "PacGetVendorId", "PacGetProductId", "PacGetVersionNumber", "PacGetVendorName",
            "PacGetProductName", "PacGetSerialNumber", "PacGetDevicePath", "PacProgramUHid", "PacSetServoStik4Way", "PacSetServoStik8Way",
            "USBButtonGetButtonCount", "USBButtonGetButtonState", "USBButtonResetState", "USBButtonSetLEDState",
        ];
        foreach (var info in new[] { x64, x86 })
        {
            foreach (string name in sdkNames.Where(n => n is "PacInitialize" or "PacShutdown" or "PacSetLEDState" or "PacSetLEDStates" or "PacSetCallbacks" or "Pac64SetLEDStates" or "PacGetDeviceType"))
            {
                Assert.True(info.HasExport(name), name);
            }

            Assert.True(info.HasExport(ShimInstaller.ExportMarker));
            Assert.True(info.Exports.Count >= 34, $"{info.Exports.Count} exports");
        }
    }

    [Fact]
    public void Pe_reader_gives_null_for_files_that_are_not_programs()
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.Combine("text.dll"), "hello, I am not a DLL" + new string('x', 400));
        File.WriteAllBytes(temp.Combine("tiny.dll"), [1, 2, 3]);
        File.WriteAllBytes(temp.Combine("empty.dll"), []);
        File.WriteAllBytes(temp.Combine("mz-only.dll"), [.. "MZ"u8.ToArray(), .. new byte[600]]);
        foreach (string name in new[] { "text.dll", "tiny.dll", "empty.dll", "mz-only.dll", "missing.dll" })
        {
            Assert.Null(PeInfo.TryRead(temp.Combine(name)));
        }
    }

    [SkippableFact]
    public void Pe_reader_survives_a_truncated_dll()
    {
        Skip.If(RepoPaths.Dll64 is null, "build the shim first");
        using var temp = new TempDir();
        byte[] bytes = File.ReadAllBytes(RepoPaths.Dll64!);
        foreach (int keep in new[] { 100, 300, 1024, 4096, 9000, bytes.Length / 2 })
        {
            File.WriteAllBytes(temp.Combine($"cut{keep}.dll"), bytes[..keep]);
            var ex = Record.Exception(() => PeInfo.TryRead(temp.Combine($"cut{keep}.dll")));
            Assert.Null(ex);
        }
    }

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    [SkippableFact]
    public void Installs_both_dlls_and_removes_them_again()
    {
        Skip.If(RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "build the shim first");
        using var temp = new TempDir();
        string mfme = temp.Combine("MFME");
        Directory.CreateDirectory(mfme);

        var result = ShimInstaller.Install(mfme, RepoPaths.ShimOut);

        Assert.True(result.Success, result.Message);
        Assert.Equal(Sha(RepoPaths.Dll64!), Sha(Path.Combine(mfme, "PacDrive64.dll")));
        Assert.Equal(Sha(RepoPaths.Dll32!), Sha(Path.Combine(mfme, "PacDrive32.dll")));
        Assert.True(File.Exists(Path.Combine(mfme, ShimInstaller.Marker)));
        Assert.All(ShimInstaller.Inspect(mfme), f => Assert.Equal(ShimState.Ours, f.State));

        var removed = ShimInstaller.Uninstall(mfme);
        Assert.True(removed.Success, removed.Message);
        Assert.Empty(Directory.GetFiles(mfme));
        Assert.All(ShimInstaller.Inspect(mfme), f => Assert.Equal(ShimState.Missing, f.State));
    }

    [SkippableFact]
    public void A_real_ultimarc_dll_is_kept_as_dot_original_and_comes_back_byte_for_byte()
    {
        Skip.If(RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "build the shim first");
        using var temp = new TempDir();
        string mfme = temp.Combine("MFME");
        Directory.CreateDirectory(mfme);
        byte[] foreign64 = [.. "MZ"u8.ToArray(), .. Enumerable.Range(0, 2000).Select(i => (byte)(i * 7))];
        byte[] foreign32 = [.. "MZ"u8.ToArray(), .. Enumerable.Range(0, 3000).Select(i => (byte)(i * 11))];
        File.WriteAllBytes(Path.Combine(mfme, "PacDrive64.dll"), foreign64);
        File.WriteAllBytes(Path.Combine(mfme, "PacDrive32.dll"), foreign32);
        Assert.All(ShimInstaller.Inspect(mfme), f => Assert.Equal(ShimState.Other, f.State));

        Assert.True(ShimInstaller.Install(mfme, RepoPaths.ShimOut).Success);
        Assert.Equal(foreign64, File.ReadAllBytes(Path.Combine(mfme, "PacDrive64.dll.original")));
        Assert.Equal(foreign32, File.ReadAllBytes(Path.Combine(mfme, "PacDrive32.dll.original")));
        Assert.All(ShimInstaller.Inspect(mfme), f => Assert.True(f.State == ShimState.Ours && f.BackupExists));

        // Installing again changes nothing (and above all does not overwrite the saved original with our own DLL).
        Assert.True(ShimInstaller.Install(mfme, RepoPaths.ShimOut).Success);
        Assert.Equal(foreign64, File.ReadAllBytes(Path.Combine(mfme, "PacDrive64.dll.original")));

        Assert.True(ShimInstaller.Uninstall(mfme).Success);
        Assert.Equal(foreign64, File.ReadAllBytes(Path.Combine(mfme, "PacDrive64.dll")));
        Assert.Equal(foreign32, File.ReadAllBytes(Path.Combine(mfme, "PacDrive32.dll")));
        Assert.False(File.Exists(Path.Combine(mfme, "PacDrive64.dll.original")));
        Assert.False(File.Exists(Path.Combine(mfme, ShimInstaller.Marker)));
    }

    [Fact]
    public void Uninstall_leaves_a_dll_alone_that_is_not_ours_and_nothing_to_do_is_fine()
    {
        using var temp = new TempDir();
        Assert.True(ShimInstaller.Uninstall(temp.Path).Success);

        File.WriteAllBytes(temp.Combine("PacDrive64.dll"), [.. "MZ"u8.ToArray(), .. new byte[500]]);
        var result = ShimInstaller.Uninstall(temp.Path);
        Assert.True(result.Success);
        Assert.Contains(result.Done, d => d.Contains("not ours"));
        Assert.True(File.Exists(temp.Combine("PacDrive64.dll")));
    }

    [SkippableFact]
    public void Uninstall_does_not_call_a_dll_foreign_that_it_cannot_even_read()
    {
        Skip.If(RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "build the shim first");
        using var temp = new TempDir();
        string mfme = temp.Combine("MFME");
        Directory.CreateDirectory(mfme);
        Assert.True(ShimInstaller.Install(mfme, RepoPaths.ShimOut).Success);
        string target = Path.Combine(mfme, "PacDrive64.dll");

        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))   // another program holds it open exclusively
        {
            var result = ShimInstaller.Uninstall(mfme);
            Assert.False(result.Success);          // not "left alone, all fine": the replacement is still in there
            Assert.Contains("in use", result.Message);
        }

        Assert.True(ShimInstaller.IsOurShim(target));
        Assert.True(ShimInstaller.Uninstall(mfme).Success);
        Assert.False(File.Exists(target));
    }

    [SkippableFact]
    public void Uninstall_cannot_take_out_a_dll_a_running_program_has_loaded_and_succeeds_once_it_lets_go()
    {
        Skip.If(RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "build the shim first");
        Skip.IfNot(Environment.Is64BitProcess, "the 64-bit replacement can only be loaded into a 64-bit process");
        using var temp = new TempDir();
        string mfme = temp.Combine("MFME");
        Directory.CreateDirectory(mfme);
        byte[] foreign = [.. "MZ"u8.ToArray(), .. Enumerable.Range(0, 1500).Select(i => (byte)(i * 13))];
        File.WriteAllBytes(Path.Combine(mfme, "PacDrive64.dll"), foreign);
        Assert.True(ShimInstaller.Install(mfme, RepoPaths.ShimOut).Success);
        string target = Path.Combine(mfme, "PacDrive64.dll");

        // What MFME does while it runs: it has the DLL loaded. Others can still read the file but not delete it.
        IntPtr loaded = NativeLibrary.Load(target);
        try
        {
            var result = ShimInstaller.Uninstall(mfme);
            Assert.False(result.Success, "removing a loaded DLL must not claim success");
            Assert.True(ShimInstaller.IsOurShim(target));
            Assert.Equal(foreign, File.ReadAllBytes(target + ".original"));   // the real one is still safe next to it
        }
        finally
        {
            NativeLibrary.Free(loaded);
        }

        var again = ShimInstaller.Uninstall(mfme);
        Assert.True(again.Success, again.Message);
        Assert.Equal(foreign, File.ReadAllBytes(target));
        Assert.False(File.Exists(target + ".original"));
    }

    [Fact]
    public void Installing_reports_a_missing_folder_and_a_missing_source()
    {
        using var temp = new TempDir();
        var noFolder = ShimInstaller.Install(temp.Combine("nope"), temp.Path);
        Assert.False(noFolder.Success);
        Assert.Contains("not found", noFolder.Message);

        Directory.CreateDirectory(temp.Combine("mfme"));
        var noSource = ShimInstaller.Install(temp.Combine("mfme"), temp.Combine("empty-source"));
        Assert.False(noSource.Success);
        Assert.Contains("replacement DLL", noSource.Message);
        Assert.Empty(Directory.GetFiles(temp.Combine("mfme")));
    }

    [SkippableFact]
    public void A_dll_that_is_in_use_gives_a_clear_message_and_changes_nothing_else()
    {
        Skip.If(RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "build the shim first");
        using var temp = new TempDir();
        string mfme = temp.Combine("MFME");
        Directory.CreateDirectory(mfme);
        string target = Path.Combine(mfme, "PacDrive64.dll");
        byte[] foreign = [.. "MZ"u8.ToArray(), .. new byte[700]];
        File.WriteAllBytes(target, foreign);

        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))   // like a loaded DLL
        {
            var result = ShimInstaller.Install(mfme, RepoPaths.ShimOut);
            Assert.False(result.Success);
            Assert.Contains("in use", result.Message);
        }

        Assert.Equal(foreign, File.ReadAllBytes(target));
    }

    [SkippableFact]
    public void Finds_the_mfme_programs_and_their_bitness()
    {
        Skip.If(RepoPaths.NativeTest64 is null || RepoPaths.NativeTest32 is null, "build the shim first");
        using var temp = new TempDir();
        File.Copy(RepoPaths.NativeTest64!, temp.Combine("MFME64.exe"));
        File.Copy(RepoPaths.NativeTest32!, temp.Combine("MFME.exe"));
        File.Copy(RepoPaths.NativeTest64!, temp.Combine("Notepad2.exe"));
        File.WriteAllText(temp.Combine("MFME-readme.exe"), "not a program");

        var found = ShimInstaller.FindPrograms(temp.Path).OrderBy(p => p.Exe).ToList();
        Assert.Equal([("MFME.exe", "32-bit"), ("MFME64.exe", "64-bit")], found);
        Assert.Empty(ShimInstaller.FindPrograms(temp.Combine("not-there")));
    }
}

/// <summary>The memory the replacement DLL shares with the program: written by the real DLL, read by the real reader.</summary>
public class SharedStateTests
{
    private static string Unique() => Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public void Two_readers_of_the_same_name_see_the_same_block()
    {
        string name = Unique();
        using var writer = new SharedState($@"Local\VPD.Test.{name}", $@"Local\VPD.Test.Ev.{name}");
        using var reader = new SharedState($@"Local\VPD.Test.{name}", $@"Local\VPD.Test.Ev.{name}");
        Assert.True(writer.Open());
        Assert.True(reader.Open());
        Assert.False(reader.Read().Active);

        writer.WriteForTest(0, 0x8001, devices: 2);
        writer.WriteForTest(1, 0x0004, devices: 2);

        var snapshot = reader.Read();
        Assert.True(snapshot.Active);
        Assert.Equal(2, snapshot.DeviceCount);
        Assert.Equal(Environment.ProcessId, snapshot.ClientPid);
        Assert.Equal((ushort)0x8001, snapshot.Leds[0]);
        Assert.True(snapshot.IsLit(0, 0) && snapshot.IsLit(0, 15) && !snapshot.IsLit(0, 1));
        Assert.True(snapshot.IsLit(1, 2) && !snapshot.IsLit(1, 0));
        Assert.False(snapshot.IsLit(7, 0) || snapshot.IsLit(-1, 0) || snapshot.IsLit(0, 16) || snapshot.IsLit(0, -1) || snapshot.IsLit(99, 99));
    }

    [Fact]
    public void Changes_are_announced_by_the_event_without_polling()
    {
        string name = Unique();
        using var reader = new SharedState($@"Local\VPD.Test.{name}", $@"Local\VPD.Test.Ev.{name}");
        using var writer = new SharedState($@"Local\VPD.Test.{name}", $@"Local\VPD.Test.Ev.{name}");
        var seen = new ConcurrentQueue<SharedSnapshot>();
        reader.Changed += seen.Enqueue;
        reader.Start();
        writer.Open();

        var watch = Stopwatch.StartNew();
        writer.WriteForTest(0, 0x0001);
        Wait.For("first change", () => seen.Count >= 1, 2000);
        Assert.True(watch.ElapsedMilliseconds < 200, $"took {watch.ElapsedMilliseconds} ms: the event should wake the reader at once");
        writer.WriteForTest(0, 0x0003);
        Wait.For("second change", () => seen.Count >= 2, 2000);
        Assert.Equal((ushort)3, seen.Last().Leds[0]);
    }

    [Fact]
    public void A_client_that_vanished_without_saying_goodbye_is_noticed_and_its_lamps_go_out()
    {
        string name = Unique();
        using var reader = new SharedState($@"Local\VPD.Test.{name}", $@"Local\VPD.Test.Ev.{name}");
        var seen = new ConcurrentQueue<SharedSnapshot>();
        reader.Changed += seen.Enqueue;
        reader.Start();

        // A process that has already ended: exactly what is left behind when an emulator is killed.
        using var dead = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { CreateNoWindow = true, UseShellExecute = false })!;
        dead.WaitForExit();
        reader.WriteForTest(0, 0xFFFF, devices: 2, pid: dead.Id);

        // The check may well beat the first look at the lamps: what counts is that they do not stay lit.
        Wait.For("lamps cleared", () => !reader.Read().Active && reader.Read().Leds.All(l => l == 0), 5000);
        Assert.True(reader.Read().Sequence >= 2, "the write happened and the clearing was a change after it");
    }

    [Fact]
    public void A_client_that_dies_while_its_lamps_are_lit_takes_them_out_of_the_picture()
    {
        string name = Unique();
        using var reader = new SharedState($@"Local\VPD.Test.{name}", $@"Local\VPD.Test.Ev.{name}");
        var seen = new ConcurrentQueue<SharedSnapshot>();
        reader.Changed += seen.Enqueue;
        reader.Start();

        reader.WriteForTest(0, 0x00FF, devices: 2);                 // a living client (this process)
        Wait.For("lamps shown", () => seen.Any(s => s.Active && s.Leds[0] == 0x00FF));

        using var dead = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { CreateNoWindow = true, UseShellExecute = false })!;
        dead.WaitForExit();
        reader.WriteForTest(0, 0x00FF, devices: 2, pid: dead.Id);   // ... which turns out to be gone

        Wait.For("lamps cleared", () => !reader.Read().Active && reader.Read().Leds.All(l => l == 0), 5000);
        Wait.For("the reader was told", () => seen.Last() is { Active: false } last && last.Leds.All(l => l == 0));
    }

    [Fact]
    public void A_client_that_lives_is_left_alone()
    {
        string name = Unique();
        using var reader = new SharedState($@"Local\VPD.Test.{name}", $@"Local\VPD.Test.Ev.{name}");
        reader.Start();
        reader.WriteForTest(0, 0x00F0);
        Thread.Sleep(2500);
        Assert.True(reader.Read().Active);
        Assert.Equal((ushort)0x00F0, reader.Read().Leds[0]);
    }

    [Fact]
    public void Clearing_resets_everything()
    {
        string name = Unique();
        using var state = new SharedState($@"Local\VPD.Test.{name}", $@"Local\VPD.Test.Ev.{name}");
        state.Open();
        state.WriteForTest(0, 0xFFFF);
        state.WriteForTest(3, 0x1234, devices: 4);
        state.ClearBlock();
        var snapshot = state.Read();
        Assert.False(snapshot.Active);
        Assert.All(snapshot.Leds, l => Assert.Equal((ushort)0, l));
        Assert.Equal(0, snapshot.DeviceCount);
    }

    [Fact]
    public void A_snapshot_before_open_is_idle_and_dispose_twice_is_fine()
    {
        var state = new SharedState($@"Local\VPD.Test.{Unique()}", $@"Local\VPD.Test.Ev.{Unique()}");
        Assert.False(state.IsOpen);
        Assert.False(state.Read().Active);
        state.Dispose();
        state.Dispose();
    }
}

/// <summary>
/// The real replacement DLL, called like MFME would call it, with this program's reader on the other side.
/// These use the real names (Local\VirtualPacDrive.State.v1), so they step aside when something else uses the DLL right now.
/// </summary>
public class ShimEndToEndTests
{
    private static void SkipIfInUse(SharedState probe)
    {
        probe.Open();
        Skip.If(probe.Read().Active, "another program is using the PacDrive replacement DLL right now");
    }

    [SkippableFact]
    public void An_sdk_style_wrapper_lights_outputs_and_the_reader_sees_them()
    {
        Skip.IfNot(SdkStyleWrapper.Available, "needs the 64-bit DLL (shim\\build.ps1) in a 64-bit test process");
        Environment.SetEnvironmentVariable("VIRTUAL_PACDRIVE_DEVICES", "2");
        using var state = new SharedState();
        SkipIfInUse(state);
        var seen = new ConcurrentQueue<SharedSnapshot>();
        state.Changed += seen.Enqueue;
        state.Start();

        try
        {
            Assert.Equal(2, SdkStyleWrapper.PacInitialize());
            Wait.For("client announced", () => seen.Any(s => s.Active && s.ClientPid == Environment.ProcessId && s.DeviceCount == 2));
            Assert.Equal(Process.GetCurrentProcess().ProcessName, state.Read().ClientName);

            // The things MFME does: a whole word at once, and single outputs.
            Assert.True(SdkStyleWrapper.PacSetLEDStates(0, 0x8001));
            Wait.For("word on device 1", () => state.Read().Leds[0] == 0x8001);
            Assert.True(SdkStyleWrapper.PacSetLEDState(1, 3, true));
            Assert.True(SdkStyleWrapper.PacSetLEDState(1, 5, true));
            Wait.For("bits on device 2", () => state.Read().Leds[1] == (1 << 3 | 1 << 5));
            Assert.True(SdkStyleWrapper.PacSetLEDState(1, 3, false));
            Wait.For("bit off", () => state.Read().Leds[1] == 1 << 5);
            Assert.True(state.Read().IsLit(0, 15));

            // What a program may ask without breaking: bad ids and the 64-output calls of the other devices.
            Assert.False(SdkStyleWrapper.PacSetLEDStates(2, 0xFFFF));
            Assert.False(SdkStyleWrapper.PacSetLEDStates(-1, 0xFFFF));
            Assert.False(SdkStyleWrapper.Pac64SetLEDStates(0, 0, 0xFF));
            Assert.Equal(1, SdkStyleWrapper.PacGetDeviceType(0));
            Assert.Equal(0xD209, SdkStyleWrapper.PacGetVendorId(0));
            Assert.Equal(0x1500, SdkStyleWrapper.PacGetProductId(0));
            Assert.Equal((ushort)0x8001, state.Read().Leds[0]);
        }
        finally
        {
            SdkStyleWrapper.PacShutdown();
        }

        Wait.For("lamps out and client gone after PacShutdown", () => !state.Read().Active && state.Read().Leds.All(l => l == 0));
    }

    [SkippableFact]
    public void The_number_of_virtual_pacdrives_follows_the_setting()
    {
        Skip.IfNot(SdkStyleWrapper.Available, "needs the 64-bit DLL (shim\\build.ps1) in a 64-bit test process");
        using var state = new SharedState();
        SkipIfInUse(state);
        try
        {
            foreach (var (setting, expected) in new[] { ("1", 1), ("2", 2), ("8", 8), ("0", 1), ("99", 8) })
            {
                Environment.SetEnvironmentVariable("VIRTUAL_PACDRIVE_DEVICES", setting);
                Assert.Equal(expected, SdkStyleWrapper.PacInitialize());
                SdkStyleWrapper.PacShutdown();
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("VIRTUAL_PACDRIVE_DEVICES", null);
            SdkStyleWrapper.PacShutdown();
        }
    }

    [SkippableTheory]
    [InlineData("x86")]
    [InlineData("x64")]
    public void A_program_of_either_bitness_driving_its_dll_is_seen_by_this_reader(string arch)
    {
        string? dll = arch == "x86" ? RepoPaths.Dll32 : RepoPaths.Dll64;
        string exe = Path.Combine(RepoPaths.ShimOut, arch, "shim_drive.exe");
        Skip.If(dll is null || !File.Exists(exe), "build the shim first (shim\\build.ps1)");

        using var state = new SharedState();
        SkipIfInUse(state);
        var seen = new ConcurrentQueue<SharedSnapshot>();
        state.Changed += seen.Enqueue;
        state.Start();

        // shim_drive does what an emulator does: initialise, set lamps, keep them for a while, shut down.
        var info = new ProcessStartInfo(exe, $"\"{dll}\" 2500")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        info.Environment["VIRTUAL_PACDRIVE_DEVICES"] = "2";
        using var process = Process.Start(info)!;
        try
        {
            string? first = process.StandardOutput.ReadLine();
            Assert.Equal("READY devices=2", first);

            var snapshot = state.Read();
            Assert.True(snapshot.Active);
            Assert.Equal(process.Id, snapshot.ClientPid);
            Assert.Equal("shim_drive", snapshot.ClientName);
            Assert.Equal(2, snapshot.DeviceCount);
            Assert.Equal(0xA5A5 | 0x0002, snapshot.Leds[0]);       // 0xA5A5 plus the single output 1 set afterwards
            Assert.Equal((ushort)0x5A5A, snapshot.Leds[1]);
            Assert.True(snapshot.IsLit(0, 0) && snapshot.IsLit(0, 1) && !snapshot.IsLit(0, 3));
            Assert.True(snapshot.IsLit(1, 1) && !snapshot.IsLit(1, 0));
            Assert.Equal(1 << 16, snapshot.ShimVersion);            // the DLL says who it is: version 1.0
        }
        finally
        {
            Assert.True(process.WaitForExit(15000), "shim_drive did not finish");
        }

        Assert.Equal(0, process.ExitCode);
        Wait.For("lamps out after the program shut the DLL down", () => !state.Read().Active && state.Read().Leds.All(l => l == 0));
        Assert.Contains(seen, s => s.Active && s.ClientName == "shim_drive");
        Assert.True(Wait.Until(() => seen.Last() is { Active: false }), "the last change seen was: " + string.Join(" | ", seen.Select(s => $"active={s.Active} leds0={s.Leds[0]:X} pid={s.ClientPid}")));
    }

    [SkippableFact]
    public void A_program_that_is_killed_leaves_no_lamps_lit()
    {
        string exe = Path.Combine(RepoPaths.ShimOut, "x64", "shim_drive.exe");
        Skip.If(RepoPaths.Dll64 is null || !File.Exists(exe), "build the shim first (shim\\build.ps1)");

        using var state = new SharedState();
        SkipIfInUse(state);
        state.Start();
        var info = new ProcessStartInfo(exe, $"\"{RepoPaths.Dll64}\" 60000") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var process = Process.Start(info)!;
        Assert.StartsWith("READY", process.StandardOutput.ReadLine());
        Wait.For("lamps lit", () => state.Read().Active && state.Read().Leds[0] != 0);

        process.Kill();                                             // no PacShutdown, like a crashed emulator
        process.WaitForExit();
        Wait.For("lamps cleared by the dead-client check", () => !state.Read().Active && state.Read().Leds.All(l => l == 0), 6000);
    }
}