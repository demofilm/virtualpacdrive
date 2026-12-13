using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VirtualPacDrive.Tests.Support;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.ViewModels;
using VirtualPacDrive.UI.Views;

namespace VirtualPacDrive.Tests.Ui;

/// <summary>
/// The real window, drawn into memory: every page in both languages must draw something sensible, and the controls answer to
/// the mouse and the keyboard like a person would use them. (The manual's pictures are made in <see cref="ManualScreenshots"/>.)
/// </summary>
public class WindowTests
{
    internal static MainWindow OpenWindow(UiHarness ui, int width = 1280, int height = 800)
    {
        var window = new MainWindow { Width = width, Height = height };
        window.Attach(ui.Host);
        window.Show();
        Pump();
        return window;
    }

    internal static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    internal static WriteableBitmap Frame(Window window)
    {
        Pump();
        return window.CaptureRenderedFrame() ?? throw new InvalidOperationException("The window did not draw a frame.");
    }

    /// <summary>How many different colours the picture has: a blank or half-drawn window has very few.</summary>
    internal static int Colors(WriteableBitmap frame)
    {
        using var buffer = frame.Lock();
        var colors = new HashSet<int>();
        unsafe
        {
            var pixels = (int*)buffer.Address;
            int count = buffer.Size.Width * buffer.Size.Height;
            for (int i = 0; i < count; i += 7)
            {
                colors.Add(pixels[i]);
            }
        }

        return colors.Count;
    }

    [Theory]
    [InlineData("en")]
    [InlineData("nl")]
    public void Every_page_draws(string language)
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true, language: language);
            var window = OpenWindow(ui);
            try
            {
                string[] pages = ["deck", "connections", "settings", "diagnostics", "help"];
                var vm = window.ViewModel!;
                for (int page = 0; page < pages.Length; page++)
                {
                    vm.Page = page;
                    vm.Tick();
                    var frame = Frame(window);
                    Assert.True(Colors(frame) > 40, $"The {pages[page]} page ({language}) looks blank: {Colors(frame)} colours");
                }
            }
            finally
            {
                window.Close();
                window.Detach();
            }
        });
    }

    // ---- the real controls, driven like a person would ---------------------------------------------------------------

    private static List<Border> CellBorders(Window window) =>
        [.. window.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("cell")).OrderBy(b => ((KeyCellViewModel)b.DataContext!).Slot)];

    private static Point CenterOf(Visual window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
        ?? throw new InvalidOperationException("The control is not on screen.");

    private static void Click(Window window, Control control)
    {
        var point = CenterOf(window, control);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Pump();
    }

    private static T Find<T>(Window window, Func<T, bool> where) where T : Control =>
        window.GetVisualDescendants().OfType<T>().First(where);

    [Fact]
    public void A_click_on_a_key_selects_it_and_in_play_mode_presses_it()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            var window = OpenWindow(ui);
            try
            {
                var vm = window.ViewModel!;
                var cells = CellBorders(window);
                Assert.Equal(32, cells.Count);
                Assert.True(cells.All(c => c.Bounds.Width > 40 && Math.Abs(c.Bounds.Width - c.Bounds.Height) < 0.5), "the keys are square");

                Click(window, cells[5]);
                Assert.Equal(5, vm.Deck.SelectedSlot);
                Assert.Contains("selected", cells[5].Classes);
                Assert.DoesNotContain("selected", cells[0].Classes);
                Assert.Equal("START", vm.Deck.Editor.Label);
                Assert.Empty(ui.Engine.Server!.Buttons);

                vm.Deck.PlayMode = true;
                Pump();
                var point = CenterOf(window, cells[0]);
                window.MouseDown(point, MouseButton.Left);
                Wait.For("button down", () => ui.Engine.Server!.Buttons.Contains((3, true)));
                window.MouseUp(point, MouseButton.Left);
                Wait.For("button up", () => ui.Engine.Server!.Buttons.Contains((3, false)));
                Assert.Equal(5, vm.Deck.SelectedSlot);                   // play mode does not select

                // The right mouse button does nothing.
                int count = ui.Engine.Server!.Buttons.Count;
                window.MouseDown(point, MouseButton.Right);
                window.MouseUp(point, MouseButton.Right);
                Wait.Never("a right click pressing a key", () => ui.Engine.Server!.Buttons.Count != count);
            }
            finally
            {
                window.Close();
                window.Detach();
            }
        });
    }

    [Fact]
    public void Typing_in_the_name_box_changes_the_key_on_the_deck()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var window = OpenWindow(ui);
            try
            {
                var vm = window.ViewModel!;
                var box = Find<TextBox>(window, t => t.AcceptsReturn && t.Text == "HOLD 1" && t.Height == 60);
                box.Focus();
                Pump();
                box.Text = "GO";
                Pump();
                Assert.Equal("GO", ui.Panel.ActiveProfile.Keys[0]!.Label);

                // Ctrl+Z in a text box is the box's own undo, not the deck's.
                window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Pump();
                Assert.Equal("GO", ui.Panel.ActiveProfile.Keys[0]!.Label);

                // Out of the box, Ctrl+Z undoes the last change on the deck.
                Find<ComboBox>(window, _ => true).Focus();
                Pump();
                window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
                Pump();
                Assert.Equal("HOLD 1", ui.Panel.ActiveProfile.Keys[0]!.Label);
                Assert.Equal("HOLD 1", vm.Deck.Editor.Label);
            }
            finally
            {
                window.Close();
                window.Detach();
            }
        });
    }

    [Fact]
    public void The_key_box_records_every_key_including_the_ones_the_window_uses_itself()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var window = OpenWindow(ui);
            try
            {
                var editor = window.ViewModel!.Deck.Editor;
                var box = Find<TextBox>(window, t => t.Name == "KeyBox");
                box.Focus();
                Pump();
                Assert.Equal(Loc.T("editor.key.waiting"), editor.CaptureHint);

                window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
                Assert.Equal("F5", ui.Panel.ActiveProfile.Keys[0]!.Key);
                window.KeyRelease(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);

                window.KeyPress(Key.F1, RawInputModifiers.None, PhysicalKey.F1, null);      // would open the manual anywhere else
                Assert.Equal("F1", ui.Panel.ActiveProfile.Keys[0]!.Key);
                Assert.Empty(ui.Platform.Opened);
                Assert.Empty(ui.Platform.Messages);

                window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");      // would undo anywhere else
                Assert.Equal("Z", ui.Panel.ActiveProfile.Keys[0]!.Key);
                Assert.Equal(VirtualPacDrive.Core.Model.KeyModifiers.Ctrl, ui.Panel.ActiveProfile.Keys[0]!.Modifiers);
                Assert.Equal("HOLD 1", ui.Panel.ActiveProfile.Keys[0]!.Label);

                window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);   // a text box would move its cursor
                Assert.Equal("Left", ui.Panel.ActiveProfile.Keys[0]!.Key);
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                Assert.Equal("Space", ui.Panel.ActiveProfile.Keys[0]!.Key);
                Assert.Equal(VirtualPacDrive.Core.Model.KeyModifiers.None, ui.Panel.ActiveProfile.Keys[0]!.Modifiers);
                Assert.Equal("", editor.CaptureHint);                // a key was taken: the "press a key" prompt has done its job
            }
            finally
            {
                window.Close();
                window.Detach();
            }
        });
    }

    [Fact]
    public void F1_opens_the_manual_from_anywhere_on_the_page()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var window = OpenWindow(ui);
            try
            {
                Find<ComboBox>(window, _ => true).Focus();
                Pump();
                window.KeyPress(Key.F1, RawInputModifiers.None, PhysicalKey.F1, null);
                Pump();
                Wait.For("manual opened or reported missing", () => ui.Platform.Opened.Count + ui.Platform.Messages.Count == 1);
            }
            finally
            {
                window.Close();
                window.Detach();
            }
        });
    }

    [Fact]
    public void The_eyedropper_is_driven_by_enter_and_escape_in_the_window()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var window = OpenWindow(ui);
            try
            {
                var editor = window.ViewModel!.Deck.Editor;
                ui.Platform.Cursor = new VirtualPacDrive.Core.Model.Rgb(0, 128, 255);
                editor.PickColorCommand.Execute(null);
                Pump();
                Assert.True(editor.Picking);
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                Pump();
                Assert.False(editor.Picking);
                Assert.Equal("#0080FF", ui.Panel.ActiveProfile.Keys[0]!.Color);

                ui.Platform.Cursor = new VirtualPacDrive.Core.Model.Rgb(255, 0, 0);
                editor.PickColorCommand.Execute(null);
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Assert.False(editor.Picking);
                Assert.Equal("#0080FF", ui.Panel.ActiveProfile.Keys[0]!.Color);
            }
            finally
            {
                window.Close();
                window.Detach();
            }
        });
    }

    [Fact]
    public void The_navigation_and_the_profile_list_drive_the_view_models()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness();
            var window = OpenWindow(ui);
            try
            {
                var vm = window.ViewModel!;
                var nav = Find<ListBox>(window, l => l.Classes.Contains("nav"));
                for (int page = 0; page < 5; page++)
                {
                    nav.SelectedIndex = page;
                    Pump();
                    Assert.Equal(page, vm.Page);
                }

                vm.Page = 0;
                Pump();
                var combo = Find<ComboBox>(window, c => c.Width == 280);
                combo.SelectedItem = EngineHarness.KeyboardProfile;
                Pump();
                Assert.Equal(EngineHarness.KeyboardProfile, ui.Panel.ActiveProfile.Name);

                // The pages that are not shown are not on screen at all (they would otherwise cost drawing time).
                vm.Page = MainViewModel.PageSettings;
                Pump();
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("cell") && b.IsEffectivelyVisible);
            }
            finally
            {
                window.Close();
                window.Detach();
            }
        });
    }

    [Fact]
    public void Switching_the_language_changes_the_texts_that_are_on_screen()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(language: "en");
            var window = OpenWindow(ui);
            try
            {
                string[] Texts() => [.. window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];
                Assert.Contains("Deck", Texts());
                Assert.Contains("Connections", Texts());
                Loc.Instance.Apply("nl");
                Pump();
                Assert.Contains("Paneel", Texts());
                Assert.Contains("Koppelingen", Texts());
                Assert.DoesNotContain("Deck", Texts());
                Loc.Instance.Apply("en");
                Pump();
                Assert.Contains("Deck", Texts());
            }
            finally
            {
                window.Close();
                window.Detach();
            }
        });
    }

    [Fact]
    public void The_keys_on_screen_follow_the_lamps_of_the_machine()
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(withServer: true);
            ui.Engine.WaitForLink();
            var window = OpenWindow(ui);
            try
            {
                var vm = window.ViewModel!;
                vm.Tick();
                var dark = vm.Deck.Cells[0].Image;
                Assert.NotNull(dark);

                ui.Engine.Server!.SendOutputs(3);                      // MSME lights channel 3 = HOLD 1
                Wait.For("lit", () => ui.Panel.IsLit(0));
                ui.Panel.Flush();
                vm.Tick();
                Assert.NotSame(dark, vm.Deck.Cells[0].Image);

                ui.Engine.Server.SendOutputs();
                Wait.For("dark again", () => !ui.Panel.IsLit(0));
                ui.Panel.Flush();
                vm.Tick();
                Pump();
                Assert.True(Colors(Frame(window)) > 40);
            }
            finally
            {
                window.Close();
                window.Detach();
            }
        });
    }

    [Theory]
    [InlineData("en")]
    [InlineData("nl")]
    public void The_smallest_window_still_draws_every_page(string language)
    {
        Ui.Run(() =>
        {
            using var ui = new UiHarness(language: language);
            var window = OpenWindow(ui, 1100, 700);
            try
            {
                Assert.Equal(1100, window.MinWidth);
                Assert.Equal(700, window.MinHeight);
                var vm = window.ViewModel!;
                var cells = CellBorders(window);
                Assert.True(cells.All(c => c.Bounds.Width > 40), "the keys stay readable at the smallest size");
                for (int page = 0; page < 5; page++)
                {
                    vm.Page = page;
                    vm.Tick();
                    Assert.True(Colors(Frame(window)) > 40, $"page {page} ({language})");
                }
            }
            finally
            {
                window.Close();
                window.Detach();
            }
        });
    }
}
