using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Saves;
using SpireHost;

namespace SpireCoach;

/// <summary>What the two versions of the game offer a mod: files, the log, the version, the list of mods. v0.115.0 has functions for it, which are used there; v0.111.1 has only its own parts.</summary>
internal static class Storage
{
    internal static IFiles Of() => Versions.New ? NewFiles() : new OfTheOlderGame();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IFiles NewFiles() => new OfTheGame();

    /// <summary>The game's log of this session, without account numbers and the name of the user's folder; null: it cannot be read.</summary>
    internal static string LogText() => Versions.New ? NewLogText() : OldLogText();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string NewLogText() => ModHelper.GetLogText();

    /// <summary>The same steps as in v0.115.0, with the same cleaning by the game's own function.</summary>
    private static string OldLogText()
    {
        using var file = Godot.FileAccess.Open(ProjectSettings.GetSetting("debug/file_logging/log_path", "user://logs/godot.log").AsString(), Godot.FileAccess.ModeFlags.Read);
        if (file == null)
        {
            return null;
        }
        const ulong Most = 8388608;
        ulong length = file.GetLength();
        if (length > Most)
        {
            file.Seek(length - Most);
            file.GetLine(); // the rest of a line
        }
        return LogSanitizer.Sanitize(System.Text.Encoding.UTF8.GetString(file.GetBuffer((long)(length - file.GetPosition()))));
    }

    internal static string GameVersion() => ReleaseInfoManager.Instance.ReleaseInfo?.Version;

    internal static bool IsLoaded(string mod) => ModManager.GetLoadedMods().Any(m => m.manifest?.id == mod);

    /// <summary>The storage the game gives every mod since v0.115.0.</summary>
    private sealed class OfTheGame : IFiles
    {
        private ModStorage _storage;

        private ModStorage Storage => _storage ??= ModStorage.For(Entry.Id);

        public string Read(string name) => Storage.ReadText(name);

        public bool Write(string name, string text) => Storage.WriteText(name, text);

        public byte[] Shipped(string name) => Storage.ReadModFolderBytes(name);

        public IReadOnlyList<string> List() => Storage.List();

        public bool Delete(string name) => Storage.Delete(name);

        public void Show(string name)
        {
            if (!ShowFile(name))
            {
                Storage.ShowFolder();
            }
        }
    }

    /// <summary>What ModStorage of v0.115.0 makes of the id "SpireCoach": the id in small letters and the first 16 digits of its SHA-256.</summary>
    private const string Folder = "spirecoach-477daee982b70366";

    private static string Root => UserDataPathProvider.GetAccountScopedBasePath("mod_data") + "/" + Folder;

    /// <summary>The file manager with this file marked; false: it does not lie there.</summary>
    private static bool ShowFile(string name)
    {
        string file = Root + "/data/" + name;
        return Godot.FileAccess.FileExists(file) && OS.ShellShowInFileManager(ProjectSettings.GlobalizePath(file)) == Error.Ok;
    }

    /// <summary>
    /// v0.111.1: the files are written by the class the game writes its own saves with, into the very folder that v0.115.0 gives this mod, so that nothing is lost when the player
    /// changes the version. Names come only from this mod and never hold a folder.
    /// </summary>
    private sealed class OfTheOlderGame : IFiles
    {
        private GodotFileIo _io;

        private GodotFileIo Io
        {
            get
            {
                if (_io == null)
                {
                    DirAccess.MakeDirRecursiveAbsolute(Root + "/data");
                    _io = new GodotFileIo(Root + "/data");
                }
                return _io;
            }
        }

        public string Read(string name) => Io.FileExists(name) ? Io.ReadFile(name) : null;

        public bool Write(string name, string text)
        {
            Io.WriteFile(name, System.Text.Encoding.UTF8.GetBytes(string.IsNullOrEmpty(text) ? "\n" : text));
            return true;
        }

        public byte[] Shipped(string name)
        {
            string folder = ModManager.GetLoadedMods().FirstOrDefault(static m => m.manifest?.id == Entry.Id)?.path;
            string file = folder == null ? null : folder.Replace('\\', '/').TrimEnd('/') + "/" + name;
            return file != null && Godot.FileAccess.FileExists(file) ? Godot.FileAccess.GetFileAsBytes(file) : null;
        }

        public IReadOnlyList<string> List()
        {
            return Io.GetFilesInDirectory("");
        }

        public bool Delete(string name)
        {
            Io.DeleteFile(name);
            return !Io.FileExists(name);
        }

        public void Show(string name)
        {
            _ = Io;
            if (!ShowFile(name))
            {
                OS.ShellShowInFileManager(ProjectSettings.GlobalizePath(Root));
            }
        }
    }
}

/// <summary>"Skip" in the choice between bundles of cards: only in v0.115.0.</summary>
internal static class NewScreens
{
    internal static bool CanSkipBundles(NChooseABundleSelectionScreen window) => Versions.New && CanSkipN(window);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CanSkipN(NChooseABundleSelectionScreen window) => window._canSkip;

    internal static MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl SkipBundles(NChooseABundleSelectionScreen window) => Versions.New ? SkipN(window) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl SkipN(NChooseABundleSelectionScreen window) => window._skipButton;
}
