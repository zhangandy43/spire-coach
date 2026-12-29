using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace SpireCoach;

/// <summary>
/// Nobody has to start over because of this mod. The first time the game runs with any mod it copies the player's saves to the place it uses with mods. With Steam Cloud on, its
/// next step is to delete every local file the cloud does not have, and so the fresh copy is gone again: no progress, no "continue" (read in the game, seen in tests, v0.111.1 and v0.115.0).
/// The game knows the right step itself: when the cloud holds nothing yet, it sends the local files there instead. It only asks whether the cloud is empty, and the player's saves without mods
/// are in it. Here the question is asked about the saves with mods. Only in the one start in which the game has made that copy, and only when the cloud has no save with mods from another
/// computer. The saves without mods are never read, written or deleted here.
/// </summary>
internal static class SaveKeep
{
    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.ShouldOverwriteCloudWithLocal)) ?? throw new MissingMethodException(nameof(SaveManager), nameof(SaveManager.ShouldOverwriteCloudWithLocal)),
            postfix: new HarmonyMethod(typeof(SaveKeep), nameof(Decided)));
    }

    private static void Decided(SaveManager __instance, ref bool __result)
    {
        if (__result || !ModManager.UnmoddedSavesWereCopied)
        {
            return;
        }
        bool keep = false;
        Guard.Run("first copy of the saves", () => keep = OnlyHere(__instance));
        __result = keep; // after an error: the game's own way
    }

    /// <summary>The copy is here, and the cloud has nothing of the kind.</summary>
    private static bool OnlyHere(SaveManager saves)
    {
        if (saves._saveStore is not CloudSaveStore store)
        {
            return false;
        }
        string profile = ProfileSaveManager.GetProfileSavePath();
        if (!store.LocalStore.FileExists(profile))
        {
            return false;
        }
        foreach (string path in Files().Prepend(profile))
        {
            if (!path.Contains("modded/", StringComparison.Ordinal))
            {
                Log.Warn($"[{Entry.Id}] first copy of the saves: the path is not that of the saves with mods, left to the game.", 1);
                return false;
            }
            if (store.CloudStore.FileExists(path))
            {
                Log.Info($"[{Entry.Id}] first copy of the saves: the cloud has saves with mods already, left to the game.", 1);
                return false;
            }
        }
        for (int i = 1; i <= 3; i++)
        {
            string history = RunHistorySaveManager.GetHistoryPath(i);
            if (!history.Contains("modded/", StringComparison.Ordinal) || store.CloudStore.DirectoryExists(history) && store.CloudStore.GetFilesInDirectory(history).Length > 0)
            {
                Log.Info($"[{Entry.Id}] first copy of the saves: the cloud has old runs with mods already, left to the game.", 1);
                return false;
            }
        }
        Log.Info($"[{Entry.Id}] first copy of the saves: kept, and sent to the cloud by the game.", 1);
        return true;
    }

    private static IEnumerable<string> Files()
    {
        for (int i = 1; i <= 3; i++)
        {
            yield return ProgressSaveManager.GetProgressPathForProfile(i);
            yield return RunSaveManager.GetRunSavePath(i, "current_run.save");
            yield return RunSaveManager.GetRunSavePath(i, "current_run_mp.save");
            yield return PrefsSaveManager.GetPrefsPath(i);
        }
    }
}
