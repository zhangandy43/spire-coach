using Godot;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Runs;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>
/// The advisor's in-game settings ("提示" on the top bar, Ctrl+F12): one switch per kind of advice and per thing drawn
/// on the game screen, "全部打开" / "全部关闭", and the master switch that turns the whole advisor off (nothing is computed or drawn)
/// or back on. Saved at once. A pop-up like the Board: a fixed design stage scaled to the window, on the mod's own CanvasLayer.
/// </summary>
internal static class SettingsPanel
{
    internal static bool Open;

    private const float H = 1076;
    private const int Pad = 28;

    /// <summary>English words need more room: a wider panel, wider switches, and hints a little larger, because the Latin letters are smaller.</summary>
    private static float W => Chinese ? 960 : 1240;
    private static float SwitchW => Chinese ? 252 : 330;
    private static int HintSize => Chinese ? 14 : 15;

    private static CanvasLayer _layer;
    private static Control _root, _stage;
    private static ColorRect _backdrop;
    private static RichTextLabel _title, _status, _kindsTitle, _viewTitle, _footer, _logText;
    private static Button _close, _master, _allOn, _allOff, _logButton;
    private static readonly List<(Settings.Feature F, Button B, RichTextLabel Hint)> Rows = new List<(Settings.Feature, Button, RichTextLabel)>();
    private static (string Language, bool Curve) _builtFor;
    private static string _statusText = "";
    private static long _nextMs;

    private static readonly Color Gold = new Color(1f, 0.85f, 0.35f);
    private static readonly Color Grey = new Color(0.6f, 0.6f, 0.6f);

    internal static void Toggle()
    {
        Open = !Open;
        if (Open)
        {
            Board.Open = false; // one pop-up at a time
        }
        Log.Info($"[{Entry.Id}] settings panel {(Open ? "opened" : "closed")}.", 1);
    }

    private static StyleBoxFlat Box(Color bg, Color border, int radius, int pad)
    {
        var s = new StyleBoxFlat { BgColor = bg, BorderColor = border };
        s.SetBorderWidthAll(border.A > 0 ? 2 : 0);
        s.SetCornerRadiusAll(radius);
        s.SetContentMarginAll(pad);
        s.ContentMarginLeft = s.ContentMarginRight = 2 * pad;
        return s;
    }

    private static RichTextLabel Text(float x, float y, float w, float h, int size)
    {
        var t = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = false,
            ScrollActive = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(x, y),
            Size = new Vector2(w, h),
        };
        t.AddThemeColorOverride("default_color", new Color(0.92f, 0.92f, 0.92f));
        t.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f));
        t.AddThemeConstantOverride("outline_size", 5);
        t.AddThemeFontSizeOverride("normal_font_size", size);
        if (Fonts.OfTheGame() is { } font)
        {
            t.AddThemeFontOverride("normal_font", font);
        }
        _stage.AddChild(t);
        return t;
    }

    private static Button MakeButton(float x, float y, float w, float h, int size, Action onPress)
    {
        var b = new Button
        {
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            Position = new Vector2(x, y),
            Size = new Vector2(w, h),
            ClipText = true,
        };
        b.AddThemeStyleboxOverride("normal", Box(new Color(0.12f, 0.12f, 0.15f, 1f), new Color(1f, 1f, 1f, 0.25f), 8, 6));
        b.AddThemeStyleboxOverride("hover", Box(new Color(0.18f, 0.16f, 0.12f, 1f), new Color(1f, 0.85f, 0.35f, 0.9f), 8, 6));
        b.AddThemeStyleboxOverride("pressed", Box(new Color(0.18f, 0.16f, 0.12f, 1f), new Color(1f, 0.85f, 0.35f, 1f), 8, 6));
        b.AddThemeStyleboxOverride("disabled", Box(new Color(0.08f, 0.08f, 0.1f, 1f), new Color(1f, 1f, 1f, 0.08f), 8, 6));
        b.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        b.AddThemeFontSizeOverride("font_size", size);
        b.AddThemeColorOverride("font_hover_color", new Color(1f, 0.95f, 0.7f));
        b.AddThemeColorOverride("font_disabled_color", new Color(0.4f, 0.4f, 0.4f));
        if (Fonts.OfTheGame(bold: true) is { } font)
        {
            b.AddThemeFontOverride("font", font);
        }
        b.Pressed += () => Guard.Run("button", onPress);
        _stage.AddChild(b);
        return b;
    }

    private static bool Ensure()
    {
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null)
        {
            return false;
        }
        (string, bool) want = (Fonts.Key, Brain.KnowsWinChance);
        if (_layer != null && GodotObject.IsInstanceValid(_layer))
        {
            if (_builtFor == want)
            {
                return _layer.IsInsideTree();
            }
            _layer.QueueFree(); // another language, or the network has been loaded in the meantime and brings a switch
        }
        _builtFor = want;
        _layer = new CanvasLayer { Layer = 123, Name = Entry.Id + "Settings", Visible = false };
        _root = new Control { MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.6f), MouseFilter = Control.MouseFilterEnum.Stop };
        _backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _backdrop.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                Open = false; // a click outside closes it
            }
        };
        _root.AddChild(_backdrop);
        _stage = new Panel { Size = new Vector2(W, H), MouseFilter = Control.MouseFilterEnum.Stop };
        _stage.AddThemeStyleboxOverride("panel", Box(new Color(0.04f, 0.045f, 0.06f, 0.97f), new Color(1f, 0.85f, 0.35f, 0.55f), 14, 0));
        _root.AddChild(_stage);

        _title = Text(Pad, 18, W - 2 * Pad - 180, 44, 30);
        _title.Text = $"[color=#ffd95a]{T("尖塔教练设置")}[/color]";
        _status = Text(Pad, 62, W - 2 * Pad - 180, 56, 19); // room for two lines
        _close = MakeButton(W - Pad - 160, 20, 160, 46, 24, () => Open = false);
        _close.Text = T("关闭 ×");

        float y = 120;
        _master = MakeButton(Pad, y, W - 2 * Pad, 58, 24, ToggleMaster);
        y += 58 + 14;
        float half = (W - 2 * Pad - 16) / 2;
        _allOn = MakeButton(Pad, y, half, 46, 22, () => SetAll(true));
        _allOn.Text = T("全部打开");
        _allOff = MakeButton(Pad + half + 16, y, half, 46, 22, () => SetAll(false));
        _allOff.Text = T("全部关闭");
        y += 46 + 18;

        Rows.Clear();
        _kindsTitle = Text(Pad, y, W - 2 * Pad, 32, 21);
        _kindsTitle.Text = $"[color=#d8d0b8]{T("给哪些决定出建议")}[/color]  [color=#8a8a8a]{T("点一下切换，关掉的不会送去模型计算")}[/color]";
        y += 36;
        y = AddRows(Settings.KindFeatures, y) + 12;
        _viewTitle = Text(Pad, y, W - 2 * Pad, 32, 21);
        _viewTitle.Text = $"[color=#d8d0b8]{T("游戏画面上显示什么")}[/color]";
        y += 36;
        y = AddRows(Settings.ViewFeatures, y) + 4;
        _logButton = MakeButton(Pad, y, SwitchW, 42, 20, ExportLog);
        _logButton.Text = T("保存日志");
        _logText = Text(Pad + SwitchW + 10, y - 1, W - 2 * Pad - SwitchW - 10, 46, 16);
        _logText.Text = LogHint;
        y += 42 + 12;
        _footer = Text(Pad, y, W - 2 * Pad, H - y - 12, 17);
        _footer.Text = $"[color=#8a8a8a]{T("设置会马上保存，下次开游戏照旧。F12：临时隐藏 / 显示提示；Shift+F12：详细面板；Ctrl+F12：本设置。完全关闭后，顶栏只留一个灰色的“提示·关”按钮，点它就能重新开启。")}[/color]";

        _layer.AddChild(_root);
        _statusText = "";
        tree.Root.CallDeferred(Node.MethodName.AddChild, _layer);
        return false; // in the next picture it is there
    }

    /// <summary>Two columns of switches: a button "名称：开 / 关" and a grey hint under it.</summary>
    private static float AddRows(Settings.Feature[] all, float y)
    {
        Settings.Feature[] features = Array.FindAll(all, static f => f.There());
        float colW = (W - 2 * Pad - 24) / 2;
        for (int i = 0; i < features.Length; i++)
        {
            Settings.Feature f = features[i];
            float x = Pad + (i % 2) * (colW + 24);
            float ry = y + (i / 2) * 62;
            Button b = MakeButton(x, ry, SwitchW, 42, 20, () => ToggleFeature(f));
            b.Alignment = HorizontalAlignment.Left;
            b.TooltipText = f.Hint();
            RichTextLabel hint = Text(x + SwitchW + 10, ry + 2, colW - SwitchW - 10, 56, HintSize); // room for two lines
            hint.Text = $"[color=#8a8a8a]{f.Hint()}[/color]";
            Rows.Add((f, b, hint));
        }
        return y + ((features.Length + 1) / 2) * 62;
    }

    private static void ToggleFeature(Settings.Feature f)
    {
        f.Next();
        Changed($"{f.Key} {(f.On ? "on" : "off")}{(f.On && f.Ways.Length > 0 ? $" ({f.Ways[f.Way].Id})" : "")}");
    }

    private static void SetAll(bool on)
    {
        foreach (Settings.Feature f in Settings.KindFeatures.Concat(Settings.ViewFeatures))
        {
            if (f.Key is not ("no_curse" or "fight_percent" or "show_win" or "reload"))
            {
                f.On = on; // these are a rule and a taste, not kinds of advice: they stay as chosen
            }
        }
        if (on)
        {
            Settings.Enabled = true;
            Settings.Show = true;
        }
        Changed(on ? "all on" : "all off");
    }

    private static void ToggleMaster()
    {
        Settings.Enabled = !Settings.Enabled;
        if (Settings.Enabled)
        {
            Settings.Show = true;
        }
        Changed(Settings.Enabled ? "advisor switched ON" : "advisor switched OFF");
    }

    private static string LogHint => $"[color=#8a8a8a]{T("出了问题、想发给别人看时用。Steam号码和用户文件夹的路径会先换掉，但仍可能含有玩家名称，公开前请先检查。只存成一个文件，不会发送到任何地方。")}[/color]";
    private static Task<Func<string>> _export;
    private static string _exportName = "";

    private static void ExportLog()
    {
        if (_export != null)
        {
            return;
        }
        var characters = (RunManager.Instance?.State?.Players ?? Enumerable.Empty<MegaCrit.Sts2.Core.Entities.Players.Player>()).Select(static p => p.Character?.Id.Entry).Where(static c => c != null).ToList();
        _exportName = LogExport.FileName(DateTime.Now, characters);
        _logText.Text = $"[color=#ffd95a]{T("正在保存…")}[/color]";
        _export = LogExport.Make(_exportName);
    }

    /// <summary>The result line, as soon as the copy is done.</summary>
    private static void ExportTick()
    {
        if (_export is not { IsCompleted: true } done)
        {
            return;
        }
        _export = null;
        if (done.IsCompletedSuccessfully && done.Result == null)
        {
            _logText.Text = $"[color=#7ee07e]{T("已保存：{0}", _exportName)}[/color]";
            Log.Info($"[{Entry.Id}] log copied.", 1);
            Store.ShowFolder();
            return;
        }
        _logText.Text = $"[color=#ff9a9a]{(done.IsCompletedSuccessfully ? done.Result() : T("日志没有保存成功。"))}[/color]";
        Log.Warn($"[{Entry.Id}] the log was not copied: {done.Exception?.GetBaseException().Message ?? "see above"}", 1);
    }

    private static void Changed(string what)
    {
        Settings.Save();
        Advisor.Clear(); // the next frame asks again under the new switches
        _nextMs = 0;
        Log.Info($"[{Entry.Id}] settings: {what}.", 1);
    }

    internal static void Hide()
    {
        if (_layer != null && GodotObject.IsInstanceValid(_layer))
        {
            _layer.Visible = false;
        }
    }

    internal static void Update(long now)
    {
        if (!Open)
        {
            Hide();
            return;
        }
        if (!Ensure())
        {
            return;
        }
        _layer.Visible = true;
        ExportTick();
        Vector2 screen = _root.GetViewportRect().Size;
        float s = Math.Min(1f, Math.Min(screen.X / (W + 80), screen.Y / (H + 60)) * 1.15f);
        s = Math.Min(s, Math.Min(screen.X / (W + 40), screen.Y / (H + 30)));
        _stage.Scale = new Vector2(s, s);
        _stage.Position = (screen - new Vector2(W, H) * s) / 2f;
        if (now < _nextMs)
        {
            return;
        }
        _nextMs = now + 300;
        bool on = Settings.Enabled;
        string status = !on ? $"[color=#9a9a9a]{T("已完全关闭：不计算，也不记录。")}[/color]"
            : Status.Now() is { Length: > 0 } wrong ? $"[color=#ffd95a]{wrong}[/color]"
            : $"[color=#7ee07e]{T("神经网络运行中")}[/color]" + (Settings.Show ? "" : $"  [color=#ffd95a]{T("（提示已用 F12 临时隐藏）")}[/color]");
        if (status != _statusText)
        {
            _statusText = status;
            _status.Text = status;
        }
        _master.Text = on ? T("尖塔教练：开启中 —— 点这里完全关闭") : T("尖塔教练：已关闭 —— 点这里重新开启");
        _master.AddThemeColorOverride("font_color", on ? Gold : new Color(1f, 0.6f, 0.6f));
        foreach (var (f, b, hint) in Rows)
        {
            b.Disabled = !on;
            b.Text = T("{0}：{1}", f.Label(), f.State);
            string h = $"[color=#8a8a8a]{f.HintNow}[/color]";
            if (hint.Text != h)
            {
                hint.Text = h;
            }
            b.AddThemeColorOverride("font_color", f.On && on ? Gold : Grey);
        }
        _allOn.Disabled = false;
        _logButton.Disabled = _export != null;
        _allOff.Disabled = !on;
    }
}
