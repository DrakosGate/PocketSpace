namespace PocketSpace.Platform;

/// <summary>Where the platform layer's log lines go: the console on desktop, logcat on Android.</summary>
public static class HostLog
{
    public static Action<string> Sink { get; set; } = Console.WriteLine;

    public static void Write(string message) => Sink(message);
}
