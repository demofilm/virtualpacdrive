using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Threading;
using VirtualPacDrive.Core.Engine;
using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Model;
using VirtualPacDrive.Core.Util;
using VirtualPacDrive.UI.Localization;
using VirtualPacDrive.UI.Services;

namespace VirtualPacDrive.UI.ViewModels;

/// <summary>A ready-made profile in the "New" menu.</summary>
public sealed class TemplateItem(string id, string title, string description, ICommand create)
{
    public string Id { get; } = id;

    public string Title { get; } = title;

    public string Description { get; } = description;

    public ICommand Create { get; } = create;
}

/// <summary>
/// The deck page: the 8 x 4 keys exactly as the Stream Deck shows them, the profile bar and the key editor. All changes go
/// through <see cref="EditProfile"/>: the profile is copied, changed and handed to the engine (which owns it from then on), so
/// the deck and the window never see a half-made change, and "undo" is a pile of earlier copies.
/// </summary>
public sealed class DeckViewModel : ObservableObject, IDisposable
{
    private const int UndoLimit = 100;

    private readonly AppHost _host;
    private readonly Stack<Profile> _undo = new();
    private readonly DispatcherTimer _saveTimer;
    private Profile? _seenActive;
    private IReadOnlyList<Profile>? _seenProfiles;
    private bool _syncing;
    private int _selected;
    private bool _play;
    private bool _showLit;
    private string? _selectedProfileName;
    private string _profileNameEdit = "";
    private string _description = "";
    private int _targetIndex;
    private string _matchProcess = "";
    private string _matchTitle = "";
    private Profile? _dirty;
    private string _dirtyDiskName = "";
    private string? _lastCoalesce;
    private long _lastEditAt;
    private KeyDef? _copied;

    public DeckViewModel(AppHost host)
    {
        _host = host;
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _saveTimer.Tick += (_, _) => FlushSave();

        Cells = [.. Enumerable.Range(0, Profile.SlotCount).Select(i => new KeyCellViewModel(i))];
        Editor = new KeyEditorViewModel(this);

        Templates = [.. Core.Model.Templates.All.Select(t => new TemplateItem(
            t.Id,
            Loc.T($"template.{t.Id}.title"),
            Loc.T($"template.{t.Id}.desc"),
            new RelayCommand(() => NewFromTemplate(t.Id))))];

        DuplicateCommand = new RelayCommand(Duplicate);
        RenameCommand = new AsyncCommand(RenameAsync);
        DeleteCommand = new AsyncCommand(DeleteAsync);
        ImportCommand = new AsyncCommand(ImportAsync);
        ExportCommand = new AsyncCommand(ExportAsync);
        UndoCommand = new RelayCommand(Undo, () => _undo.Count > 0);
        DismissWelcomeCommand = new RelayCommand(() =>
        {
            _host.Config.WelcomeDismissed = true;
            _host.SaveConfigSoon();
            Raise(nameof(ShowWelcome));
        });

        _host.Closing += FlushSave;
        Loc.Instance.PropertyChanged += OnLanguage;

        Sync(initial: true);
    }

    public AppHost Host => _host;

    public PanelEngine Engine => _host.Engine;

    public IPlatform Platform => _host.Platform;

    public ObservableCollection<KeyCellViewModel> Cells { get; }

    public KeyEditorViewModel Editor { get; }

    public ObservableCollection<string> ProfileNames { get; } = [];

    public IReadOnlyList<TemplateItem> Templates { get; }

    public ICommand DuplicateCommand { get; }

    public ICommand RenameCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand ImportCommand { get; }

    public ICommand ExportCommand { get; }

    public ICommand UndoCommand { get; }

    public ICommand DismissWelcomeCommand { get; }

    public bool ShowWelcome => !_host.Config.WelcomeDismissed;

    public bool HasCopiedKey => _copied is not null;

    // ---- selection and modes ----------------------------------------------------------------------------------------

    public int SelectedSlot => _selected;

    public void Select(int slot)
    {
        slot = Math.Clamp(slot, 0, Profile.SlotCount - 1);
        _selected = slot;
        foreach (var cell in Cells)
        {
            cell.IsSelected = cell.Slot == slot;
        }

        Editor.Load(slot);
        Raise(nameof(SelectedSlot));
    }

    /// <summary>Play: a click on a key works as a press on the Stream Deck. Edit: a click selects the key.</summary>
    public bool PlayMode
    {
        get => _play;
        set
        {
            if (Set(ref _play, value))
            {
                if (value)
                {
                    ShowLit = false;
                }

                Raise(nameof(EditMode));
                Raise(nameof(ModeHint));
            }
        }
    }

    public bool EditMode
    {
        get => !_play;
        set => PlayMode = !value;
    }

    public string ModeHint => Loc.T(_play ? "deck.hint.play" : "deck.hint.edit");

    /// <summary>All keys lit, to judge the colours without a machine running.</summary>
    public bool ShowLit
    {
        get => _showLit;
        set
        {
            if (Set(ref _showLit, value))
            {
                Engine.PreviewLit = value;
            }
        }
    }

    // ---- the window clicks on a key ----------------------------------------------------------------------------------

    /// <summary>The mouse went down (<paramref name="down"/>) or up on a key.</summary>
    public void PointerOnCell(int slot, bool down)
    {
        var cell = Cells[slot];
        if (_play)
        {
            if (down && !cell.IsDown)
            {
                cell.IsDown = true;
                Engine.PressSlot(slot, true);
            }
            else if (!down && cell.IsDown)
            {
                cell.IsDown = false;
                Engine.PressSlot(slot, false);
            }

            return;
        }

        if (down)
        {
            Select(slot);
        }
    }

    /// <summary>Presses the key for a moment, as if it was tapped on the deck.</summary>
    public async Task TestPressAsync(int slot)
    {
        Engine.PressSlot(slot, true);
        await Task.Delay(180);
        Engine.PressSlot(slot, false);
    }

    // ---- profile bar ----------------------------------------------------------------------------------------------------

    public string? SelectedProfileName
    {
        get => _selectedProfileName;
        set
        {
            if (value is null || _syncing)
            {
                Set(ref _selectedProfileName, value);
                return;
            }

            if (Set(ref _selectedProfileName, value) && !SameName(value, Engine.ActiveProfile.Name))
            {
                FlushSave();
                Engine.Activate(value);
                Sync();
            }
        }
    }

    public string ProfileNameEdit
    {
        get => _profileNameEdit;
        set => Set(ref _profileNameEdit, value ?? "");
    }

    /// <summary>The name box lost focus or Enter was pressed: take the new name if it is usable.</summary>
    public void CommitName()
    {
        string wanted = (_profileNameEdit ?? "").Trim();
        string current = Engine.ActiveProfile.Name;
        if (wanted.Length == 0 || wanted == current)
        {
            ProfileNameEdit = current;
            return;
        }

        if (Engine.Profiles.Any(p => SameName(p.Name, wanted) && !SameName(p.Name, current)))
        {
            Engine.Notice(Loc.F("deck.name.taken", wanted));
            ProfileNameEdit = current;
            return;
        }

        EditProfile(p => p.Name = wanted);
        FlushSave();
        Sync();
    }

    public string Description
    {
        get => _description;
        set
        {
            if (Set(ref _description, value ?? "") && !_syncing)
            {
                string text = _description;
                EditProfile(p => p.Description = text, "description");
            }
        }
    }

    /// <summary>0 = the buttons go to MSME over the controller link, 1 = the keyboard.</summary>
    public int TargetIndex
    {
        get => _targetIndex;
        set
        {
            if (Set(ref _targetIndex, Math.Clamp(value, 0, 1)) && !_syncing)
            {
                var target = (InputTarget)_targetIndex;
                EditProfile(p => p.Target = target);
                Editor.RefreshTexts();
            }
        }
    }

    public string MatchProcess
    {
        get => _matchProcess;
        set
        {
            if (Set(ref _matchProcess, value ?? "") && !_syncing)
            {
                string text = _matchProcess;
                EditProfile(p => p.MatchProcess = text, "matchprocess");
            }
        }
    }

    public string MatchTitle
    {
        get => _matchTitle;
        set
        {
            if (Set(ref _matchTitle, value ?? "") && !_syncing)
            {
                string text = _matchTitle;
                EditProfile(p => p.MatchTitle = text, "matchtitle");
            }
        }
    }

    // ---- editing ----------------------------------------------------------------------------------------------------------

    /// <summary>Changes one key (a new key when the slot was empty).</summary>
    public void EditKey(int slot, Action<KeyDef> change, string? coalesce = null) =>
        EditProfile(p =>
        {
            var key = p.Keys[slot];
            if (key is null)
            {
                key = new KeyDef();
                p.Keys[slot] = key;
            }

            change(key);
        }, coalesce);

    /// <summary>
    /// Changes the active profile: a copy is changed and given to the engine, the old one goes on the undo pile.
    /// Edits with the same <paramref name="coalesce"/> name within a moment (typing a label) count as one undo step.
    /// </summary>
    public void EditProfile(Action<Profile> change, string? coalesce = null)
    {
        var old = Engine.ActiveProfile;
        var copy = old.Clone();
        change(copy);

        long now = Environment.TickCount64;
        bool merge = coalesce is not null && coalesce == _lastCoalesce && now - _lastEditAt < 1500 && _undo.Count > 0;
        if (!merge)
        {
            _undo.Push(old);
            while (_undo.Count > UndoLimit)
            {
                // A Stack has no "drop the oldest": rebuild without it. Rare (100 steps), cheap.
                var keep = _undo.Reverse().Skip(1).ToArray();
                _undo.Clear();
                foreach (var p in keep)
                {
                    _undo.Push(p);
                }
            }
        }

        _lastCoalesce = coalesce;
        _lastEditAt = now;

        MarkDirty(old.Name);
        Engine.Update(copy, old.Name);
        _dirty = copy;
        _seenActive = Engine.ActiveProfile;
        Raise(nameof(CanUndo));
        (UndoCommand as RelayCommand)?.RaiseCanExecuteChanged();

        RefreshCellTexts();
        ScheduleSave();
    }

    public bool CanUndo => _undo.Count > 0;

    public void Undo()
    {
        if (_undo.Count == 0)
        {
            return;
        }

        var current = Engine.ActiveProfile;
        var restored = _undo.Pop().Clone();
        MarkDirty(current.Name);
        Engine.Update(restored, current.Name);
        _dirty = restored;
        _seenActive = Engine.ActiveProfile;
        _lastCoalesce = null;
        Raise(nameof(CanUndo));
        (UndoCommand as RelayCommand)?.RaiseCanExecuteChanged();

        LoadProfileFields();
        RefreshCellTexts();
        Editor.Load(_selected);
        ScheduleSave();
    }

    public void CopyKey(int slot)
    {
        _copied = Engine.ActiveProfile.Keys[slot]?.Clone();
        Raise(nameof(HasCopiedKey));
        (Editor.PasteKeyCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    public void PasteKey(int slot)
    {
        if (_copied is null)
        {
            return;
        }

        var copy = _copied.Clone();
        EditProfile(p => p.Keys[slot] = copy);
        Editor.Load(slot);
    }

    /// <summary>Swaps the selected key with its neighbour: "left", "right", "up" or "down". The selection follows the key.</summary>
    public void MoveKey(int slot, string direction)
    {
        int column = slot % Profile.Columns;
        int row = slot / Profile.Columns;
        switch (direction)
        {
            case "left" when column > 0:
                column--;
                break;
            case "right" when column < Profile.Columns - 1:
                column++;
                break;
            case "up" when row > 0:
                row--;
                break;
            case "down" when row < Profile.Rows - 1:
                row++;
                break;
            default:
                return;
        }

        int other = row * Profile.Columns + column;
        EditProfile(p => (p.Keys[slot], p.Keys[other]) = (p.Keys[other], p.Keys[slot]));
        Select(other);
    }

    // ---- profiles ---------------------------------------------------------------------------------------------------------

    private void NewFromTemplate(string id)
    {
        var template = Core.Model.Templates.All.First(t => t.Id == id);
        var profile = template.Create();
        profile.Name = UniqueName(AppHost.ProfileText(id) ?? template.Title);
        if (AppHost.ProfileText(id + ".note") is { Length: > 0 } note)
        {
            profile.Description = note;
        }

        FlushSave();
        Engine.Save(profile);
        Engine.Activate(profile.Name);
        Sync();
    }

    private void Duplicate()
    {
        FlushSave();
        var copy = Engine.ActiveProfile.Clone();
        copy.Name = UniqueName(CopyName(copy.Name));
        copy.MatchTitle = "";
        Engine.Save(copy);
        Engine.Activate(copy.Name);
        Sync();
    }

    /// <summary>"X" becomes "X copy"; a copy of "X copy" is "X copy (2)" and not "X copy copy".</summary>
    internal static string CopyName(string name)
    {
        string suffix = " " + Loc.T("deck.copy.suffix");
        string baseName = System.Text.RegularExpressions.Regex.Replace(name.Trim(), @" \(\d+\)$", "");
        return baseName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? baseName : baseName + suffix;
    }

    private async Task RenameAsync()
    {
        string? name = await Platform.PromptAsync(Loc.T("deck.rename.title"), Loc.T("deck.rename.message"), Engine.ActiveProfile.Name);
        if (name is null)
        {
            return;
        }

        ProfileNameEdit = name;
        CommitName();
    }

    private async Task DeleteAsync()
    {
        if (Engine.Profiles.Count <= 1)
        {
            await Platform.MessageAsync(Loc.T("deck.delete.title"), Loc.T("deck.delete.last"));
            return;
        }

        string name = Engine.ActiveProfile.Name;
        if (!await Platform.ConfirmAsync(Loc.T("deck.delete.title"), Loc.F("deck.delete.confirm", name)))
        {
            return;
        }

        FlushSave();
        _dirty = null;
        Engine.Delete(name);
        Sync();
    }

    private async Task ImportAsync()
    {
        string? path = await Platform.PickFileAsync(Loc.T("deck.import.title"), Loc.T("deck.file.profile"), "*.json", save: false);
        if (path is null)
        {
            return;
        }

        FlushSave();
        try
        {
            var profile = Engine.Store.Import(path);
            Engine.ReloadProfiles();
            Engine.Activate(profile.Name);
            Sync();
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            await Platform.MessageAsync(Loc.T("deck.import.title"), Loc.F("deck.import.failed", ex.Message));
        }
    }

    private async Task ExportAsync()
    {
        var profile = Engine.ActiveProfile;
        string? path = await Platform.PickFileAsync(
            Loc.T("deck.export.title"), Loc.T("deck.file.profile"), "*.json", save: true, ProfileStore.FileNameFor(profile.Name) + ".json");
        if (path is null)
        {
            return;
        }

        try
        {
            Engine.Store.Export(profile, path);
            Engine.Notice(Loc.F("deck.export.done", path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Platform.MessageAsync(Loc.T("deck.export.title"), ex.Message);
        }
    }

    /// <summary>A name that no profile has yet ("X", "X (2)", ...).</summary>
    public string UniqueName(string wanted)
    {
        if (Engine.Profiles.All(p => !SameName(p.Name, wanted)))
        {
            return wanted;
        }

        for (int i = 2; ; i++)
        {
            string candidate = $"{wanted} ({i})";
            if (Engine.Profiles.All(p => !SameName(p.Name, candidate)))
            {
                return candidate;
            }
        }
    }

    // ---- saving ----------------------------------------------------------------------------------------------------------

    // A profile that was changed is written a moment later (typing a label is one write, not one per letter).
    private void MarkDirty(string diskNameBefore)
    {
        if (_dirty is null)
        {
            _dirtyDiskName = diskNameBefore;
            return;
        }

        if (!SameName(_dirty.Name, diskNameBefore))
        {
            // The change before was on another profile: write that one first.
            FlushSave();
            _dirtyDiskName = diskNameBefore;
        }
    }

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Writes a changed profile to disk now.</summary>
    public void FlushSave()
    {
        _saveTimer.Stop();
        var dirty = _dirty;
        if (dirty is null)
        {
            return;
        }

        _dirty = null;
        try
        {
            Engine.Store.Save(dirty);
            if (!SameName(_dirtyDiskName, dirty.Name))
            {
                Engine.Store.Delete(_dirtyDiskName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Saving the profile failed", ex);
            Engine.Notice(Loc.F("deck.save.failed", ex.Message));
        }
    }

    // ---- keeping the window in step with the engine -------------------------------------------------------------------

    /// <summary>Called by the window's timer: pictures, profile list, active profile.</summary>
    public void Tick()
    {
        Sync();
        Editor.Tick();
    }

    private void Sync(bool initial = false)
    {
        bool activeChanged = !ReferenceEquals(_seenActive, Engine.ActiveProfile);
        bool listChanged = !ReferenceEquals(_seenProfiles, Engine.Profiles);

        if (listChanged || initial)
        {
            _seenProfiles = Engine.Profiles;
            var names = Engine.Profiles.Select(p => p.Name).ToList();
            if (!ProfileNames.SequenceEqual(names))
            {
                _syncing = true;
                try
                {
                    ProfileNames.Clear();
                    foreach (string name in names)
                    {
                        ProfileNames.Add(name);
                    }
                }
                finally
                {
                    _syncing = false;
                }
            }
        }

        if (activeChanged || initial)
        {
            _seenActive = Engine.ActiveProfile;
            if (!initial)
            {
                // Someone else (a deck key, the window in front) changed the profile: earlier steps belong to another one.
                _undo.Clear();
                Raise(nameof(CanUndo));
                (UndoCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }

            LoadProfileFields();
            RefreshCellTexts();
            if (!initial)
            {
                Editor.Load(_selected);
            }
        }

        // Rebuilding the list makes the combo box forget its selection: always put the active profile back.
        if (!SameName(_selectedProfileName, Engine.ActiveProfile.Name) || _selectedProfileName != Engine.ActiveProfile.Name)
        {
            _syncing = true;
            try
            {
                SelectedProfileName = Engine.ActiveProfile.Name;
            }
            finally
            {
                _syncing = false;
            }
        }

        foreach (var cell in Cells)
        {
            cell.Refresh(Engine);
        }

        if (initial)
        {
            Cells[_selected].IsSelected = true;
            Editor.Load(_selected);
        }
    }

    private void LoadProfileFields()
    {
        var profile = Engine.ActiveProfile;
        _syncing = true;
        try
        {
            ProfileNameEdit = profile.Name;
            Description = profile.Description;
            TargetIndex = (int)profile.Target;
            MatchProcess = profile.MatchProcess;
            MatchTitle = profile.MatchTitle;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RefreshCellTexts()
    {
        var profile = Engine.ActiveProfile;
        for (int i = 0; i < Cells.Count; i++)
        {
            var key = profile.Keys[i];
            var cell = Cells[i];
            if (key is null || key.IsBlank)
            {
                cell.ToolTipText = Loc.T("deck.cell.empty");
                cell.Badge = "";
                continue;
            }

            var parts = new List<string> { key.Label.Replace("\n", " ").Replace("- ", "-") };
            if (key.Channel >= 0)
            {
                parts.Add($"{Loc.T("unit.channel")} {key.Channel}");
            }

            if (key.Key.Length > 0)
            {
                parts.Add($"{Loc.T("unit.key")} {KeyTable.Describe(key.Key, key.Modifiers)}");
            }

            if (key.Action is not (KeyActionKind.Default or KeyActionKind.None or KeyActionKind.Keyboard or KeyActionKind.PanelButton))
            {
                parts.Add(Loc.T($"editor.action.{(int)key.Action}"));
            }

            cell.ToolTipText = string.Join("  ·  ", parts);
            cell.Badge = key.Channel >= 0 ? key.Channel.ToString() : "";
        }
    }

    private void OnLanguage(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Item[]")
        {
            RaiseAll();
            RefreshCellTexts();
            Editor.RefreshTexts();
        }
    }

    private static bool SameName(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        FlushSave();
        _host.Closing -= FlushSave;
        Loc.Instance.PropertyChanged -= OnLanguage;
        if (_showLit)
        {
            Engine.PreviewLit = false;
        }
    }
}
