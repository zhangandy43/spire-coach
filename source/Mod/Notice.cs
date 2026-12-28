using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Logging;

namespace SpireCoach;

/// <summary>One plain sentence at the top left of the screen, for half a minute: why the mod shows nothing. For the few cases in which there is no panel to say it.</summary>
internal static class Notice
{
    private const double Seconds = 30;

    /// <param name="text">asked for only when it is drawn: before the main menu the language of the game is not known yet</param>
    internal static void Say(Func<string> text)
    {
        try
        {
            Callable.From(() => Show(text)).CallDeferred(); // may be called from any thread
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] the reason could not be shown: {e.Message}", 1);
        }
    }

    private static void Show(Func<string> text)
    {
        try
        {
            if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null)
            {
                return;
            }
            var layer = new CanvasLayer { Layer = 124, Name = Entry.Id + "Notice" };
            var label = new Label { Text = Hud.Lines(text()), Position = new Vector2(24, 24), MouseFilter = Control.MouseFilterEnum.Ignore };
            label.AddThemeFontSizeOverride("font_size", 22);
            label.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.35f));
            label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f));
            label.AddThemeConstantOverride("outline_size", 8);
            if (Fonts.OfTheGame() is { } font)
            {
                label.AddThemeFontOverride("font", font);
            }
            layer.AddChild(label);
            tree.Root.AddChild(layer);
            tree.CreateTimer(Seconds).Timeout += () => Guard.Run("notice", () =>
            {
                if (GodotObject.IsInstanceValid(layer))
                {
                    layer.QueueFree();
                }
            });
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] the reason could not be shown: {e.Message}", 1);
        }
    }
}

/// <summary>
/// A small grey line at the lower left of the main menu, as long as the mod is off for a reason of its own (<see cref="Status.Off"/>). It belongs to the menu:
/// it goes with it and comes back with the next one.
/// </summary>
internal static class MenuLine
{
    private const ulong EveryMs = 300;

    private static Node _menu;
    private static Label _label;
    private static string _text = "";
    private static ulong _nextMs;

    /// <summary>The game has built its main menu.</summary>
    internal static void At(Node menu)
    {
        (_menu, _label, _text, _nextMs) = (menu, null, "", 0);
        Refresh();
    }

    /// <summary>Every frame: that a file is damaged is known only after the menu stands.</summary>
    internal static void Refresh()
    {
        if (_menu == null || Time.GetTicksMsec() < _nextMs)
        {
            return;
        }
        _nextMs = Time.GetTicksMsec() + EveryMs;
        try
        {
            if (!GodotObject.IsInstanceValid(_menu))
            {
                (_menu, _label) = (null, null);
                return;
            }
            string text = Status.Off();
            if (text == _text)
            {
                return;
            }
            _text = text;
            if (_label == null)
            {
                _menu.AddChild(_label = Make());
            }
            _label.Text = text;
        }
        catch (Exception e)
        {
            _menu = null;
            Log.Warn($"[{Entry.Id}] the line at the main menu could not be shown: {e.Message}", 1);
        }
    }

    private static Label Make()
    {
        var label = new Label { Name = Entry.Id + "MenuLine", MouseFilter = Control.MouseFilterEnum.Ignore, GrowVertical = Control.GrowDirection.Begin };
        label.AddThemeFontSizeOverride("font_size", 16);
        label.AddThemeColorOverride("font_color", new Color(0.72f, 0.72f, 0.72f));
        label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f));
        label.AddThemeConstantOverride("outline_size", 5);
        if (Fonts.OfTheGame() is { } font)
        {
            label.AddThemeFontOverride("font", font);
        }
        label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft, Control.LayoutPresetMode.Minsize, 16);
        return label;
    }
}

/// <summary>
/// The fonts of everything the mod draws: those of the game, so that our words look like its own. In Chinese the game's plain font. In every other language what the game writes with in
/// that language, and behind it the Chinese one for the signs only that one has (★ ▼ ☆ ✓ ① and the thin bars).
/// </summary>
internal static class Fonts
{
    private const string Signs = "res://themes/fonts/zhs/noto_sans_mono_cjksc_regular_shared.tres";
    private const string Latin = "res://themes/kreon_regular_shared.tres", LatinBold = "res://themes/kreon_bold_shared.tres";

    private static string _language;
    private static Font _plain, _bold;

    /// <summary>Changes when the player chooses another language: what was built before has the old font and the old words.</summary>
    internal static string Key => LocManager.Instance?.Language ?? "";

    /// <summary>Null when this game has none of them any more: then Godot's own font is used.</summary>
    internal static Font OfTheGame(bool bold = false)
    {
        string language = Key;
        if (language != _language)
        {
            _language = language;
            Font signs = Load(Signs);
            _plain = Texts.Chinese ? signs : Join(FontManager.GetSubstituteFont(language, FontType.Regular) ?? Load(Latin), signs);
            _bold = Texts.Chinese ? signs : Join(FontManager.GetSubstituteFont(language, FontType.Bold) ?? Load(LatinBold), signs);
        }
        return bold ? _bold : _plain;
    }

    private static Font Load(string path) => ResourceLoader.Exists(path) ? ResourceLoader.Load<Font>(path) : null;

    /// <summary>A font of ours that takes from the second one what the first does not have. The game's own fonts stay as they are.</summary>
    private static Font Join(Font first, Font signs)
    {
        if (first == null || signs == null)
        {
            return first ?? signs;
        }
        FontVariation both = first is FontVariation v ? (FontVariation)v.Duplicate() : new FontVariation { BaseFont = first };
        var behind = new Godot.Collections.Array<Font>();
        foreach (Font f in both.Fallbacks.Count > 0 ? both.Fallbacks : both.BaseFont?.Fallbacks ?? new Godot.Collections.Array<Font>())
        {
            behind.Add(f);
        }
        behind.Add(signs);
        both.Fallbacks = behind;
        return both;
    }
}
