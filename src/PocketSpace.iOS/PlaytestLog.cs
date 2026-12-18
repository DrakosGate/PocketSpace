#if PLAYTEST_TELEMETRY
using PocketSpace.Game;
using PocketSpace.Platform;

namespace PocketSpace.IOSApp;

internal static class PlaytestLog
{
    public static Action<BalanceLog> Create(bool demo)
    {
        var bundle = Foundation.NSBundle.MainBundle;
        var build = bundle.ObjectForInfoDictionary("CFBundleVersion")?.ToString() ?? "dev";
        var version = bundle.ObjectForInfoDictionary("CFBundleShortVersionString")?.ToString();
        var source = demo ? "demo" : "player";
        var directory = demo
            ? Path.Combine(Path.GetTempPath(), "PocketSpaceDemo")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Playtests");
        var path = Path.Combine(directory, $"{source}-{build}.jsonl");
        HostLog.Write($"[Balance] Local {source} recording enabled for iOS {version} ({build})");
        return round =>
        {
            try
            {
                // Recreate the directory if the tester moved it out through Files between rounds.
                Directory.CreateDirectory(directory);
                var line = new BalanceRecord(source, round, $"iOS {version} ({build})").ToJson();
                File.AppendAllText(path, line + "\n");
                HostLog.Write($"[Balance] Appended round to {Path.GetFileName(path)}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                or NotSupportedException or System.Text.Json.JsonException)
            {
                HostLog.Write($"[Balance] Could not record round: {e.Message}");
            }
        };
    }
}
#endif
