// NetCheck FOLDER: FOLDER holds net-1.bin, net-2.bin ... and names.txt. Exit code 0: the network could be built and gave finite numbers.
using System.Diagnostics;
using System.Text.Json;

namespace SpireNet.Brain;

internal static class NetCheck
{
    private static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("usage: NetCheck FOLDER");
            return 2;
        }
        string[] parts = Directory.GetFiles(args[0], "net-*.bin").OrderBy(static x => x, StringComparer.Ordinal).ToArray();
        var file = new NetFile(parts.Select(File.ReadAllBytes).ToArray()); // says when a part is missing

        var ids = new Dictionary<(string, string), int>();
        using (JsonDocument names = JsonDocument.Parse(File.ReadAllText(Path.Combine(args[0], "names.txt"))))
        {
            foreach (JsonProperty kind in names.RootElement.GetProperty("categories").EnumerateObject())
            {
                int number = 0;
                foreach (JsonElement name in kind.Value.GetProperty("entries").EnumerateArray())
                {
                    ids[(kind.Name, name.GetString())] = number++;
                }
            }
        }

        var net = new Net(file, new Team(Team.Most - 1), new Mechs(file, (kind, name) => ids.GetValueOrDefault((kind, name), -1)));
        var rows = new RowEncoder(file);
        Console.WriteLine(net.Tune());

        var scores = new float[4096];
        rows.MakeUp(105); // a question of 105 tokens with made-up content
        float win = 0;
        for (int i = 0; i < 20; i++)
        {
            win = net.Score(rows, scores);
        }
        long from = Stopwatch.GetTimestamp();
        for (int i = 0; i < 20; i++)
        {
            win = net.Score(rows, scores);
        }
        double ms = Stopwatch.GetElapsedTime(from).TotalMilliseconds / 20;
        bool good = float.IsFinite(win) && scores.Take(rows.Actions).All(float.IsFinite);
        Console.WriteLine($"{parts.Length} number files, {rows.Actions} options, {ms:0.0} ms per question: {(good ? "good" : "NOT FINITE")}");
        Environment.Exit(good ? 0 : 1); // the helper threads never end by themselves
        return 0;
    }
}
