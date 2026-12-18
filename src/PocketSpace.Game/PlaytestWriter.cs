using System.Text.Json;

namespace PocketSpace.Game;

/// <summary>Local, opt-in playtest exports. Keep interrupted attempts outside complete-round JSONL files.</summary>
public sealed class PlaytestWriter(ISaveStorage storage, string source, string build, string appBuild, Action<string> log)
{
    public void Record(BalanceLog round)
    {
        var partial = $"partial-{build}-{round.RunId}.json";
        try
        {
            if (round.Outcome == "Partial")
            {
                storage.WriteAtomic(partial, new BalanceRecord("partial", round, appBuild).ToJson());
                return;
            }

            // Publish the whole export atomically. A kill during the write leaves both the old
            // JSONL and the last checkpoint readable. A kill after rename can leave both copies
            // of this attempt, so the importer gives the final RunId precedence.
            var path = $"{source}-{build}.jsonl";
            var line = new BalanceRecord(source, round, appBuild).ToJson();
            storage.WriteAtomic(path, storage.Read(path) + line + "\n");
            if (round.RunId != null)
                storage.Delete(partial);
            log($"[Balance] Appended round to {path}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or JsonException)
        {
            log($"[Balance] Could not record round: {e.Message}");
        }
    }
}
