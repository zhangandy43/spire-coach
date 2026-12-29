using System.Collections.Concurrent;
using System.Text;
using MegaCrit.Sts2.Core.Logging;

namespace SpireCoach;

/// <summary>Where the files are. The mod uses the game's own storage for mods; the checks use another one, without the game.</summary>
internal interface IFiles
{
    /// <summary>A text the mod has written; null: there is none.</summary>
    string Read(string name);

    bool Write(string name, string text);

    /// <summary>A file that came with the mod; null: it is missing.</summary>
    byte[] Shipped(string name);

    /// <summary>The names of the files the mod has written.</summary>
    IReadOnlyList<string> List() => Array.Empty<string>();

    bool Delete(string name) => false;

    /// <summary>Opens the folder with the written files in the file manager, this one marked if possible.</summary>
    void Show(string name) { }
}

/// <summary>
/// The files of the mod. What it writes (settings, what it remembers of a run) lies in the storage the game gives every mod; what came with it is read from its own folder. Both only through the
/// game's functions. Writing flushes the disk and can take a while, so it happens on a thread of its own; of several versions of a file that wait only the newest is written.
/// </summary>
internal static class Store
{
    private static readonly ConcurrentDictionary<string, string> Waiting = new ConcurrentDictionary<string, string>();
    private static readonly AutoResetEvent Bell = new AutoResetEvent(false);
    private static readonly object Starting = new object();
    private static Thread _writer;
    private static int _open; // files that are not on the disk yet

    /// <summary>Set by the checks before anything else is used.</summary>
    internal static IFiles Files = Storage.Of();

    /// <summary>For the start and the main menu, not for a run that is on: it reads the disk.</summary>
    internal static string Text(string name)
    {
        try
        {
            return Waiting.TryGetValue(name, out string newer) ? newer : Files.Read(name);
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] {name} could not be read: {e.Message}", 1);
            return null;
        }
    }

    /// <summary>Comes back at once; the file is written a moment later.</summary>
    internal static void Save(string name, string text)
    {
        lock (Starting)
        {
            if (_writer == null)
            {
                _writer = new Thread(WriteSafely) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = Entry.Id + " files" };
                _writer.Start();
            }
            _open += Waiting.ContainsKey(name) ? 0 : 1;
            Waiting[name] = text;
        }
        Bell.Set();
    }

    /// <summary>Waits until everything is on the disk, for a file the player is waiting for. Never on the game's main thread.</summary>
    internal static bool Finish(TimeSpan most)
    {
        var from = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref _open) > 0)
        {
            if (from.Elapsed > most)
            {
                return false;
            }
            Thread.Sleep(10);
        }
        return true;
    }

    internal static byte[] Shipped(string name)
    {
        try
        {
            return Files.Shipped(name);
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] the file {name} of the mod could not be read: {e.Message}", 1);
            return null;
        }
    }

    internal static void Show(string name) => Files.Show(name);

    internal static string ShippedText(string name) => Shipped(name) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    /// <summary>An exception that leaves a thread of its own would end the game. The next file that is saved starts a new one.</summary>
    private static void WriteSafely()
    {
        try
        {
            Write();
        }
        catch (Exception)
        {
            lock (Starting)
            {
                _writer = null;
                _open = Waiting.Count;
            }
        }
    }

    private static void Write()
    {
        while (true)
        {
            Bell.WaitOne();
            foreach (string name in Waiting.Keys)
            {
                string text;
                lock (Starting) // from here on a newer version counts as another file that waits
                {
                    if (!Waiting.TryRemove(name, out text))
                    {
                        continue;
                    }
                }
                try
                {
                    if (!Files.Write(name, text))
                    {
                        Log.Warn($"[{Entry.Id}] {name} was not saved.", 1); // the game's log says why
                    }
                }
                catch (Exception e)
                {
                    Log.Warn($"[{Entry.Id}] {name} was not saved: {e.Message}", 1);
                }
                lock (Starting)
                {
                    _open--;
                }
            }
        }
    }
}
