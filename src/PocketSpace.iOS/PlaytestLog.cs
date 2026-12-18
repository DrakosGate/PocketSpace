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
        HostLog.Write($"[Balance] Local {source} recording enabled for iOS {version} ({build})");
        return new PlaytestWriter(new FileSaveStorage(directory), source, build,
            $"iOS {version} ({build})", HostLog.Write).Record;
    }
}
#endif
