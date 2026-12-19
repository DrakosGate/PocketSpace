using System.Numerics;
using System.Text;

namespace PocketSpace.Game;

/// <summary>
/// run.snapshot: a round in progress, written when the app is backgrounded so it can be resumed if the OS closes the
/// app meanwhile (see PocketSpaceGame.Resume.cs). Kept apart from save.json, which never holds in-round state.
/// The file is one header line (format version and a checksum of the payload) and the payload in base64, since
/// <see cref="ISaveStorage"/> stores text.
/// </summary>
public static class RunSnapshot
{
    public const string FileName = "run.snapshot";

    /// <summary>Bumped whenever the payload layout changes; the reader also accepts v3 through v8 snapshots.</summary>
    public const int Version = 9; // v4 stores RNG positions, v5 adds support state, v6 adds encounters, v7 adds approaches, v8 adds Feats, v9 adds Module cargo and Beacon state

    private const string Magic = "POCKETSPACE-RUN";

    public static string Encode(byte[] payload) =>
        $"{Magic} {Version} {Checksum(payload):x16}\n{Convert.ToBase64String(payload)}\n";

    /// <summary>The payload, or null (with the reason) if the text isn't an intact snapshot of this version.</summary>
    public static byte[]? Decode(string text, out string error) => Decode(text, out error, out _);

    internal static byte[]? Decode(string text, out string error, out int version)
    {
        version = 0;
        error = "";
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var header = lines.Length == 2 ? lines[0].Split(' ') : [];
        if (header.Length != 3 || header[0] != Magic)
        {
            error = "not a run snapshot";
            return null;
        }
        if (!int.TryParse(header[1], out version) || version is not (3 or 4 or 5 or 6 or 7 or 8 or Version))
        {
            error = $"version {header[1]}, expected {Version}";
            return null;
        }
        byte[] payload;
        try
        {
            payload = Convert.FromBase64String(lines[1]);
        }
        catch (FormatException)
        {
            error = "bad payload";
            return null;
        }
        if (header[2] != $"{Checksum(payload):x16}")
        {
            error = "checksum mismatch";
            return null;
        }
        return payload;
    }

    /// <summary>FNV-1a 64: catches a truncated or damaged file before any of it is read.</summary>
    private static ulong Checksum(byte[] data)
    {
        var hash = 14695981039346656037ul;
        foreach (var b in data)
            hash = (hash ^ b) * 1099511628211ul;
        return hash;
    }
}

/// <summary>
/// Reads or writes a snapshot with the same calls: each method writes its argument and returns it, or (reading)
/// ignores it and returns the stored value. One sync routine per object then covers both directions, so the field
/// order can't drift apart. Reading throws <see cref="InvalidDataException"/> (or an <see cref="IOException"/> at the
/// end of the data) on anything out of range.
/// </summary>
public sealed class SnapshotStream
{
    /// <summary>Largest list a snapshot may hold (well above any pool cap): a damaged count can't allocate wildly.</summary>
    public const int MaxCount = 100_000;

    private readonly BinaryWriter? _writer;
    private readonly BinaryReader? _reader;

    public SnapshotStream(BinaryWriter writer) => _writer = writer;

    public SnapshotStream(BinaryReader reader) => _reader = reader;

    public bool Reading => _reader != null;

    public int Int(int value)
    {
        if (_reader != null)
            return _reader.ReadInt32();
        _writer!.Write(value);
        return value;
    }

    public uint UInt(uint value)
    {
        if (_reader != null)
            return _reader.ReadUInt32();
        _writer!.Write(value);
        return value;
    }

    public float Float(float value)
    {
        if (_reader != null)
            return _reader.ReadSingle();
        _writer!.Write(value);
        return value;
    }

    public double Double(double value)
    {
        if (_reader != null)
            return _reader.ReadDouble();
        _writer!.Write(value);
        return value;
    }

    public bool Bool(bool value)
    {
        if (_reader != null)
            return _reader.ReadBoolean();
        _writer!.Write(value);
        return value;
    }

    public string String(string value)
    {
        if (_reader != null)
            return _reader.ReadString();
        _writer!.Write(value);
        return value;
    }

    public Vector2 Vector(Vector2 value) => new(Float(value.X), Float(value.Y));

    public T Enum<T>(T value)
        where T : struct, System.Enum
    {
        var stored = Int(Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture));
        if (!Reading)
            return value;
        var read = (T)System.Enum.ToObject(typeof(T), stored);
        return System.Enum.IsDefined(read) ? read : throw new InvalidDataException($"bad {typeof(T).Name} {stored}");
    }

    /// <summary>A list length, 0..<paramref name="max"/>.</summary>
    public int Count(int count, int max = MaxCount)
    {
        var stored = Int(count);
        return stored >= 0 && stored <= max ? stored : throw new InvalidDataException($"bad count {stored}");
    }

    /// <summary>An index into a list of <paramref name="count"/> items, or -1 for none.</summary>
    public int Index(int index, int count)
    {
        var stored = Int(index);
        return stored >= -1 && stored < count ? stored : throw new InvalidDataException($"bad index {stored} of {count}");
    }

    /// <summary>Encodes what <paramref name="sync"/> writes as snapshot text.</summary>
    public static string Write(Action<SnapshotStream> sync)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
            sync(new SnapshotStream(writer));
        return RunSnapshot.Encode(buffer.ToArray());
    }

    /// <summary>Feeds a payload to <paramref name="sync"/>; the whole payload must be used.</summary>
    public static void Read(byte[] payload, Action<SnapshotStream> sync)
    {
        using var buffer = new MemoryStream(payload, writable: false);
        using var reader = new BinaryReader(buffer, Encoding.UTF8);
        sync(new SnapshotStream(reader));
        if (buffer.Position != buffer.Length)
            throw new InvalidDataException("trailing data");
    }
}
