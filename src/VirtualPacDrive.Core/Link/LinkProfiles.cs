using VirtualPacDrive.Core.Input;
using VirtualPacDrive.Core.Model;

namespace VirtualPacDrive.Core.Link;

/// <summary>Makes a deck profile from the layout MSME has loaded (the buttons MSME Link reports).</summary>
public static class LinkProfiles
{
    // Colours for buttons whose name tells nothing: taken in turn.
    private static readonly string[] Spare = [Presets.Yellow, Presets.Cyan, Presets.Purple, Presets.Lime, Presets.Pink, Presets.Orange, Presets.Blue, Presets.Amber];

    /// <summary>How many buttons fit before the helper keys (pause, mute, quick save / load, profile) start.</summary>
    public const int MaxButtons = Profile.SlotCount;

    /// <summary>
    /// One key per visible button of the layout in MSME's order (at most 32; check boxes are left out, they are settings, not
    /// buttons), coloured by what the button is called; helper keys fill the free keys at the bottom right.
    /// <paramref name="link"/> only supplies nothing yet and is there so the colours may later come from the pictures.
    /// </summary>
    public static Profile FromGame(LinkGame game, MsmeLinkClient? link = null)
    {
        var profile = new Profile
        {
            Name = game.Name.Length > 0 ? game.Name : "MSME",
            Description = $"Made from MSME ({game.Board}). Buttons are pressed over MSME Link.",
            Target = InputTarget.MsmeLink,
            LinkGame = game.Name,
        };

        var buttons = game.Buttons.Where(b => b.Visible && !b.Checkbox).ToList();
        int slot = 0;
        int spare = 0;
        foreach (var button in buttons)
        {
            if (slot >= MaxButtons)
            {
                break;
            }

            string label = LabelOf(button);
            string color = ColorOf(button, label, ref spare);
            string key = button.Keys.FirstOrDefault(KeyTable.IsKnown) ?? "";
            profile.Keys[slot++] = new KeyDef
            {
                Label = button.HasImage && button.Caption.Length == 0 ? "" : label,
                Color = color,
                LinkButton = button.Id,
                LinkLamp = button.Lamp ?? -1,
                Key = key,
                ShowPicture = button.HasImage,
            };
        }

        AddHelpers(profile, slot);
        return profile;
    }

    private static void AddHelpers(Profile profile, int used)
    {
        // From the last key backwards, only into keys that are still free (and keep one free row of buttons' worth of space intact).
        var helpers = new List<KeyDef>
        {
            new() { Label = "NEXT\nPROFILE", Color = Presets.White, Dim = 12, Action = KeyActionKind.NextProfile, Lamp = LampMode.AlwaysOff },
            new() { Label = "PREV\nPROFILE", Color = Presets.White, Dim = 12, Action = KeyActionKind.PreviousProfile, Lamp = LampMode.AlwaysOff },
            new() { Label = "QUICK\nLOAD", Color = Presets.Orange, Dim = 14, Action = KeyActionKind.MsmeAction, LinkAction = "quickLoad", Lamp = LampMode.AlwaysOff },
            new() { Label = "QUICK\nSAVE", Color = Presets.Cyan, Dim = 14, Action = KeyActionKind.MsmeAction, LinkAction = "quickSave", Lamp = LampMode.AlwaysOff },
            new() { Label = "MUTE", Color = Presets.Purple, Dim = 14, Action = KeyActionKind.MsmeAction, LinkAction = "toggleMute", Lamp = LampMode.AlwaysOff },
            new() { Label = "PAUSE", Color = Presets.Green, Dim = 14, Action = KeyActionKind.MsmeAction, LinkAction = "togglePause", Lamp = LampMode.AlwaysOff },
        };

        int target = Profile.SlotCount - 1;
        foreach (var helper in helpers)
        {
            if (target < used)
            {
                break;
            }

            profile.Keys[target--] = helper;
        }
    }

    private static string LabelOf(LinkButton button)
    {
        string caption = button.Caption.Trim();
        if (caption.Length > 0)
        {
            return caption.ToUpperInvariant();
        }

        return button.IsCoin ? "COIN" : $"BUTTON {button.Id}";
    }

    private static string ColorOf(LinkButton button, string label, ref int spare)
    {
        if (button.IsCoin)
        {
            return Presets.Amber;
        }

        string exact = Presets.ColorForLabel(label, "");
        if (exact.Length > 0)
        {
            return exact;
        }

        string[] reds = ["STOP", "CANCEL", "UITBETAL", "CLEAR"];
        string[] greens = ["START", "PLAY", "SPIN", "DEAL"];
        string[] yellows = ["HOLD"];
        string[] cyans = ["COLLECT", "TAKE", "METER", "CLUB", "CASH"];
        string[] pinks = ["GAMBLE", "RISK", "RISICO"];
        string[] oranges = ["NUDGE", "HELD", "SHIFT"];
        string[] blues = ["INZET", "STAKE", "BET", "REPEAT"];
        if (reds.Any(label.Contains))
        {
            return Presets.Red;
        }

        if (greens.Any(label.Contains))
        {
            return Presets.Green;
        }

        if (yellows.Any(label.Contains))
        {
            return Presets.Yellow;
        }

        if (cyans.Any(label.Contains))
        {
            return Presets.Cyan;
        }

        if (pinks.Any(label.Contains))
        {
            return Presets.Pink;
        }

        if (oranges.Any(label.Contains))
        {
            return Presets.Orange;
        }

        if (blues.Any(label.Contains))
        {
            return Presets.Blue;
        }

        return Spare[spare++ % Spare.Length];
    }
}
