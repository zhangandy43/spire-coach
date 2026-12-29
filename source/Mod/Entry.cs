using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using SpireHost;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>
/// Where the game starts the mod. Almost nothing happens here: the names of cards and monsters are not there yet, and the start of the game should not take longer. The
/// real work begins once the main menu stands (<see cref="AtMenu"/>). The mod only looks at the game; it never changes a run and sends nothing anywhere.
/// </summary>
[ModInitializer(nameof(Init))]
public static class Entry
{
    internal const string Id = "SpireCoach";

    /// <summary>The two versions of the game this mod was checked with: the default one and the beta one the network was taught with. Cards change with every version, so for another one the advice could be wrong.</summary>
    private static bool Supported(string game) => game == (Versions.New ? Versions.Newer : Versions.Older);

    private const string Both = Versions.Older + " / " + Versions.Newer;

    /// <summary>SpireNet Advisor gives the same kind of advice. Both together would draw every star twice.</summary>
    private const string OlderMod = "SpireNetAdvisor";

    internal static readonly string Version = typeof(Entry).Assembly.GetName().Version?.ToString(3) ?? "?";

    /// <summary>The mod works: this is the right version of the game, and the older mod is not there.</summary>
    internal static bool Active { get; private set; }

    internal static Harmony Harmony { get; private set; }

    public static void Init()
    {
        if (Guard.Run("start", Prepare))
        {
            return;
        }
        StaysOff(NotStarted);
        if (!_menuKnown)
        {
            Guard.Run("menu line", WaitForMenu);
        }
    }

    private static bool _menuKnown;

    /// <summary>Only when the start has failed so early that the game does not tell us about its main menu: then its scene is watched for it, so that the grey line comes all the same.</summary>
    private static void WaitForMenu()
    {
        if (Engine.GetMainLoop() is SceneTree tree)
        {
            tree.NodeAdded += static node =>
            {
                if (node is NMainMenu menu)
                {
                    Callable.From(() => MenuLine.At(menu)).CallDeferred();
                }
            };
        }
    }

    private static string NotStarted() => T("尖塔教练没有开启：启动时出了错。原因写在游戏日志里。");

    private static void Prepare()
    {
        Harmony = new Harmony("spirecoach");
        Harmony.Patch(AccessTools.Method(typeof(NMainMenu), nameof(NMainMenu._Ready)) ?? throw new MissingMethodException(nameof(NMainMenu), nameof(NMainMenu._Ready)),
            postfix: new HarmonyMethod(typeof(Entry), nameof(MenuReady)));
        _menuKnown = true;
        Obs.InstallMenuLoad(Harmony); // behind ours: by then it is known whether the mod is on
        Guard.Run("keep the first copy of the saves", static () => SaveKeep.Install(Harmony)); // now: the game looks at the cloud before its main menu. Without it the mod works all the same
        Log.Info($"[{Id}] v{Version} waits for the main menu.", 1);
    }

    private static bool _begun;

    /// <summary>Why the mod did not start, for the player; null: it did.</summary>
    internal static Func<string> Why { get; private set; }

    private static void StaysOff(Func<string> why)
    {
        Why = why;
        Notice.Say(why);
    }

    /// <summary>The game comes back here after every run.</summary>
    private static void MenuReady(NMainMenu __instance)
    {
        if (!_begun && Why == null) // not when the start before it has failed
        {
            _begun = true;
            if (!Guard.Run("main menu", AtMenu))
            {
                StaysOff(NotStarted);
            }
        }
        if (Active)
        {
            Guard.Run("copy of the log", LogExport.Keep);
        }
        MenuLine.At(__instance);
    }

    /// <summary>Everything is loaded now, other mods too, and a short pause does not disturb anybody.</summary>
    private static void AtMenu()
    {
        string game = Storage.GameVersion();
        if (!Supported(game))
        {
            Log.Warn($"[{Id}] off: made for {Both}, this is {game ?? "an unknown version"}.", 1);
            StaysOff(() => T("尖塔教练没有开启：它是为游戏版本 {0} 做的，现在的版本是 {1}。", Both, game ?? "?"));
            return;
        }
        if (Storage.IsLoaded(OlderMod))
        {
            Log.Warn($"[{Id}] off: {OlderMod} is loaded.", 1);
            StaysOff(() => T("尖塔教练没有开启：旧的提示器 {0} 也在运行。请在模组列表里只保留一个。", OlderMod));
            return;
        }
        Settings.Load();
        RunMemory.Read(); // now, because nothing is read from the disk during a run
        ReloadStore.Read();
        CardRewardCapture.Install(Harmony);
        TreasureCapture.Install(Harmony);
        TopBarButton.Install(Harmony);
        if (Settings.Enabled)
        {
            Load();
        }
        Advisor.Hook();
        Active = true; // last: when a step before it fails, the mod does nothing and says so
        Log.Info($"[{Id}] v{Version} on.", 1);
    }

    private static bool _loaded;

    /// <summary>The two large parts: the encoder that turns the state of the game into numbers (on this thread, it reads the game) and the network (on its own). Also called when
    /// the player switches the mod on again; in the middle of a run the encoder is made on a thread of its own as well.</summary>
    internal static void Load()
    {
        if (!_loaded)
        {
            _loaded = true;
            if (RunManager.Instance?.State == null)
            {
                Obs.EnsureLoaded();
            }
            else
            {
                Obs.LoadInBackground();
            }
            Brain.Start();
        }
    }
}
