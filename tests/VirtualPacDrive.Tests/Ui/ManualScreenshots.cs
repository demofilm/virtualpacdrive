using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using SkiaSharp;
using VirtualPacDrive.Core.Deck;
using VirtualPacDrive.Core.Link;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.Tests.Support;
using VirtualPacDrive.UI;
using VirtualPacDrive.UI.ViewModels;
using VirtualPacDrive.UI.Views;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>Tests that change something of the whole process (an environment variable) run alone, never next to other tests.</summary>
[CollectionDefinition("Alone", DisableParallelization = true)]
public sealed class AloneCollection;

/// <summary>
/// Makes the pictures of the manual from the real window (opt-in: set VPD_SCREENSHOT_DIR; nothing happens otherwise).
/// The folders shown on screen live on a temporary drive letter (subst), so no personal path ends up in a picture.
/// </summary>
[Collection("Alone")]
public class ManualScreenshots
{
    private static string? Dir => Environment.GetEnvironmentVariable("VPD_SCREENSHOT_DIR") is { Length: > 0 } d ? d : null;

    private static string? MapDrive(string target)
    {
        foreach (char letter in "QRSTUVWXYZ")
        {
            string drive = letter + ":";
            if (Directory.Exists(drive + "\\"))
            {
                continue;
            }

            if (RunSubst($"{drive} \"{target}\"") == 0)
            {
                return drive;
            }
        }

        return null;
    }

    private static int RunSubst(string args)
    {
        using var process = Process.Start(new ProcessStartInfo("subst.exe", args) { CreateNoWindow = true, UseShellExecute = false })!;
        process.WaitForExit(10000);
        return process.ExitCode;
    }

    private static void Save(WriteableBitmap frame, string name, string language) =>
        frame.Save(Path.Combine(Dir!, $"{name}-{language}.png"), PngBitmapEncoderOptions.Default);

    [SkippableTheory]
    [InlineData("nl")]
    [InlineData("en")]
    public void Make_the_pictures(string language)
    {
        Skip.If(Dir is null, "set VPD_SCREENSHOT_DIR to make the manual's pictures");
        Skip.If(RepoPaths.NativeTest64 is null || RepoPaths.Dll64 is null || RepoPaths.Dll32 is null, "the shim has not been built");
        Directory.CreateDirectory(Dir!);

        using var temp = new TempDir();
        string? drive = MapDrive(temp.Path);
        Skip.If(drive is null, "no free drive letter for the temporary drive");
        string? homeBefore = Environment.GetEnvironmentVariable("VIRTUAL_PACDRIVE_HOME");
        try
        {
            // The program's own data folder is on the temporary drive too: the settings page shows where it is.
            Environment.SetEnvironmentVariable("VIRTUAL_PACDRIVE_HOME", drive + @"\VirtualPacDrive");
            string msmeFolder = drive + @"\MSME";
            string mfmeFolder = drive + @"\MFME\MFME v20";
            Directory.CreateDirectory(msmeFolder);
            Directory.CreateDirectory(mfmeFolder);
            File.Copy(RepoPaths.NativeTest64!, Path.Combine(mfmeFolder, "MFME64.exe"));
            Assert.True(VirtualPacDrive.Core.Mfme.ShimInstaller.Install(mfmeFolder).Success);
            File.WriteAllText(MsmeFiles.SettingsPath(msmeFolder), """{"Theme":"Dark"}""");

            Ui.Run(() =>
            {
                using var ui = new UiHarness(withServer: true, withUsb: true, language: language,
                    configureServer: server => server.GameJson = FakeMsmeLink.DefaultGame(32, "Fruit machine"),
                    deck: new SimulatedDeck(name: "Stream Deck XL"),
                    configure: c =>
                    {
                        c.UsbEnabled = true;                  // (the alternative route is shown next to MSME Link)
                        c.MsmeFolder = msmeFolder;
                        c.MfmeFolder = mfmeFolder;
                        c.KeyTargets = "mfme;msme";
                    });
                Capture(ui, language);
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("VIRTUAL_PACDRIVE_HOME", homeBefore);
            RunSubst($"{drive} /D");
        }
    }

    /// <summary>A ready-made profile in the language of the window, like the first start makes it.</summary>
    private static Profile Localized(Profile profile, string id)
    {
        profile.Name = AppHost.ProfileText(id)!;
        profile.Description = AppHost.ProfileText(id + ".note")!;
        return profile;
    }

    /// <summary>MSME's output reports: which lamps are on, split over the two boards (channel 16-31 = the second one).</summary>
    private static void Lamps(UsbIpTestClient board1, UsbIpTestClient board2, params int[] channels)
    {
        int first = channels.Where(c => c < 16).Aggregate(0, (m, c) => m | (1 << c));
        int second = channels.Where(c => c >= 16).Aggregate(0, (m, c) => m | (1 << (c - 16)));
        Assert.Equal(0, board1.InterruptOut([0x00, 0xDD, (byte)(first >> 8), (byte)first]));
        Assert.Equal(0, board2.InterruptOut([0x00, 0xDD, (byte)(second >> 8), (byte)second]));
    }

    private static void Capture(UiHarness ui, string language)
    {
        // One Stream Deck XL on the table.
        ui.Host.DeckLister = () => [new DeckInfo(@"\\?\hid#vid_0fd9&pid_008f#xl", "Stream Deck XL", 32)];

        var cabinet = Localized(Templates.Dutch(InputTarget.MsmeLink, "x"), "nl-msme");
        var keyboard = Localized(Templates.Dutch(InputTarget.Keyboard, "x"), "nl-keyboard");
        var wiring = Localized(Templates.WiringTest(), "wiring");
        ui.Panel.Save(cabinet);
        ui.Panel.Save(keyboard);
        ui.Panel.Save(wiring);
        ui.Panel.Activate(cabinet.Name);
        ui.Panel.Flush();
        string[] keep = [cabinet.Name, keyboard.Name, wiring.Name];       // in English the names are the harness's own: they were overwritten
        foreach (string old in new[] { EngineHarness.MsmeProfile, EngineHarness.KeyboardProfile, EngineHarness.WiringProfile })
        {
            if (!keep.Contains(old, StringComparer.OrdinalIgnoreCase))
            {
                ui.Panel.Delete(old);
            }
        }

        // The log shows what a first start in this language does: a profile is chosen. MSME then opens both virtual PacDrives (the test
        // client does what MSME's HID library and Windows' driver do) and lights HOLD 1, HOLD 3 and START: the deck shows a running machine.
        ui.Engine.UsbTool!.Installed = true;
        Log.Clear();
        ui.Panel.Activate(wiring.Name);
        ui.Panel.Flush();
        ui.Panel.Activate(cabinet.Name);
        ui.Panel.Flush();
        int usbPort = ui.Engine.Usb!.Port;
        using var board1 = UsbIpTestClient.Import(usbPort, "1-1")!;
        using var board2 = UsbIpTestClient.Import(usbPort, "1-2")!;
        Lamps(board1, board2, 0, 3, 5, 12);
        Wait.For("lamps", () => ui.Panel.IsLit(0) && ui.Panel.IsLit(5));
        ui.Panel.Flush();

        var window = WindowTests.OpenWindow(ui, 1320, 840);
        try
        {
            var vm = window.ViewModel!;
            vm.Deck.Select(5);                                   // START: the editor shows a typical key
            vm.Tick();
            WindowTests.Pump();

            // First start: the welcome card is on top.
            Save(WindowTests.Frame(window), "welcome", language);
            vm.Deck.DismissWelcomeCommand.Execute(null);
            vm.Tick();
            WindowTests.Pump();

            // The deck page.
            Save(WindowTests.Frame(window), "deck", language);

            // The deck as the Stream Deck itself shows it.
            ui.Panel.Flush();
            SaveDeck(ui, Path.Combine(Dir!, $"deck-physical-{language}.png"));

            // The key editor, whole (the window scrolls it).
            var editorWindow = new Window
            {
                Width = 440,
                Height = 1180,
                Content = new Border { Padding = new Thickness(12), Child = new KeyEditorView { DataContext = vm.Deck.Editor } },
            };
            editorWindow.Show();
            Save(WindowTests.Frame(editorWindow), "editor", language);
            editorWindow.Close();

            // Connections, whole.
            window.Width = 1320;
            window.Height = 1530;
            vm.Page = MainViewModel.PageConnections;
            vm.Tick();
            vm.Connections.Refresh(force: true);
            Save(WindowTests.Frame(window), "connections", language);

            vm.Page = MainViewModel.PageSettings;
            window.Height = 1060;
            Save(WindowTests.Frame(window), "settings", language);

            // Diagnostics with a few lamps lit, like a machine at work.
            window.Height = 840;
            Lamps(board1, board2, 0, 3, 5, 12, 19);
            Wait.For("lamps", () => ui.Panel.BusLamp(19));
            vm.Page = MainViewModel.PageDiagnostics;
            vm.Tick();
            Save(WindowTests.Frame(window), "diagnostics", language);
        }
        finally
        {
            window.Close();
            window.Detach();
        }
    }

/// <summary>The 32 pictures the engine sends to the deck, as a picture of the deck.</summary>
    private static void SaveDeck(UiHarness ui, string path)
    {
        const int Key = 96;
        const int Gap = 14;
        const int Margin = 22;
        int width = Margin * 2 + 8 * Key + 7 * Gap;
        int height = Margin * 2 + 4 * Key + 3 * Gap;
        using var sheet = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(new SKColor(0x16, 0x16, 0x18));
        using var frame = new SKPaint { Color = new SKColor(0x0A, 0x0A, 0x0B), IsAntialias = true };
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(0, 0, width, height), 26), new SKPaint { Color = new SKColor(0x24, 0x24, 0x28), IsAntialias = true });
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(6, 6, width - 6, height - 6), 22), frame);
        for (int slot = 0; slot < 32; slot++)
        {
            var image = ui.Engine.Deck.ImageOf(slot)!;
            using var tile = new SKBitmap(new SKImageInfo(Key, Key, SKColorType.Bgra8888, SKAlphaType.Premul));
            System.Runtime.InteropServices.Marshal.Copy(image.Bgra, 0, tile.GetPixels(), image.Bgra.Length);
            canvas.DrawBitmap(tile, Margin + slot % 8 * (Key + Gap), Margin + slot / 8 * (Key + Gap));
        }

        using var data = SKImage.FromBitmap(sheet).Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }
}
