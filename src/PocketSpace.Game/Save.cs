using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

/// <summary>
/// Where save files live. Desktop uses <see cref="FileSaveStorage"/> on SDL_GetPrefPath; an Android head can pass its
/// app-data folder to the same class or provide its own implementation.
/// </summary>
public interface ISaveStorage
{
    /// <summary>Human-readable location for logs.</summary>
    string Location { get; }

    /// <summary>The file's text, or null if it doesn't exist.</summary>
    string? Read(string name);

    /// <summary>Replaces the file atomically: write a temp file, flush it to disk, then rename it over the target.</summary>
    void WriteAtomic(string name, string text);

    void Copy(string from, string to);
    bool Exists(string name);
    void Delete(string name);
}

/// <summary>Save files in a directory (created on first write).</summary>
public sealed class FileSaveStorage(string directory) : ISaveStorage
{
    public string Directory { get; } = directory;
    public string Location => Directory;

    private string PathOf(string name) => Path.Combine(Directory, name);

    public string? Read(string name) => File.Exists(PathOf(name)) ? File.ReadAllText(PathOf(name), Encoding.UTF8) : null;

    public void WriteAtomic(string name, string text)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var path = PathOf(name);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(new UTF8Encoding(false).GetBytes(text));
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true); // rename(2): readers see the old or the new file, never half of one
    }

    public void Copy(string from, string to)
    {
        var temp = PathOf(to) + ".tmp";
        File.Copy(PathOf(from), temp, overwrite: true);
        File.Move(temp, PathOf(to), overwrite: true);
    }

    public bool Exists(string name) => File.Exists(PathOf(name));

    public void Delete(string name)
    {
        if (File.Exists(PathOf(name)))
            File.Delete(PathOf(name));
    }
}

/// <summary>
/// Player settings saved in save.json. Every field is an override: null means "use the data default"
/// (data/audio.json, data/crt.json), so the tuned defaults stay in the data files and are never written back.
/// </summary>
public sealed class GameSettings
{
    public float? Master { get; set; }
    public float? Music { get; set; }
    public float? Sfx { get; set; }
    public bool? MusicMuted { get; set; }
    public bool? Crt { get; set; }

    /// <summary>The FPS counter (hub Settings); off unless set.</summary>
    public bool? ShowFps { get; set; }

    /// <summary>Star parallax from the ship's velocity (hub Settings); on unless set.</summary>
    public bool? Parallax { get; set; }

    /// <summary>Screen shake on big events (hub Settings); on unless set.</summary>
    public bool? ScreenShake { get; set; }

    /// <summary>Weapons fire without holding Fire (hub Settings); off unless set.</summary>
    public bool? AutoFire { get; set; }

    /// <summary>Toned-down flashes: no white-outs, dimmer hit flashes and glows (hub Settings); off unless set.</summary>
    public bool? ReduceFlashes { get; set; }

    /// <summary>Haptic feedback in touch play and gamepad rumble (hub Settings, shown where the device has haptics or a gamepad is connected); on unless set.</summary>
    public bool? Haptics { get; set; }

    /// <summary>Steering scheme (hub Settings); Classic unless set.</summary>
    public ControlScheme? Controls { get; set; }

    /// <summary>Controller button labels (hub Settings). Defaults to Nintendo.</summary>
    public ControllerType? ControllerType { get; set; }

    /// <summary>UI text size (hub Settings); Normal unless set.</summary>
    public TextSize? TextSize { get; set; }

    /// <summary>Virtual stick size in touch play (hub Settings); Normal unless set.</summary>
    public StickSize? StickSize { get; set; }

    /// <summary>How much of the screen the game uses (hub Settings); Full unless set.</summary>
    public PlayArea? PlayArea { get; set; }

    /// <summary>Frame-rate cap in fps, 0 for the display's own rate or null for the platform default.</summary>
    public int? FrameRate { get; set; }

    /// <summary>Second-screen mode (HUD and menus on a second display; hub Settings, shown only when one exists); off unless set.</summary>
    public bool? SecondScreen { get; set; }

    /// <summary>The first-zone controls hint was hidden for good (its "don't show again" button).</summary>
    public bool? HideControlsHint { get; set; }

    /// <summary>Controller button bindings (hub Settings, CONTROLLER BUTTONS). Saved only when not the defaults.</summary>
    public PadBindings Pad { get; } = new();

    /// <summary>The data defaults with these overrides applied (per-sound trims always come from the data).</summary>
    public AudioSettings Resolve(AudioSettings defaults) =>
        new()
        {
            Master = Master ?? defaults.Master,
            Music = Music ?? defaults.Music,
            Sfx = Sfx ?? defaults.Sfx,
            MusicMuted = MusicMuted ?? defaults.MusicMuted,
            Sounds = defaults.Sounds,
        };

    public void Clear()
    {
        Master = Music = Sfx = null;
        MusicMuted = Crt = ShowFps = Parallax = ScreenShake = ReduceFlashes = SecondScreen = Haptics = AutoFire = null;
        Controls = null;
        ControllerType = null;
        TextSize = null;
        StickSize = null;
        PlayArea = null;
        FrameRate = null;
        HideControlsHint = null;
        Pad.Reset();
    }
}

/// <summary>
/// save.json (GDD 13.5): versioned, written atomically with one .bak, corrupt files recover from the .bak, older
/// versions migrate, unknown keys are preserved. It holds banked ore, Workshop levels, lifetime stats and settings;
/// never in-round state, so quitting mid-round banks nothing.
/// </summary>
public sealed class SaveSystem(ISaveStorage storage)
{
    public const int CurrentVersion = 1;
    public const string FileName = "save.json";
    public const string BackupName = "save.json.bak";
    public const string CorruptName = "save.json.corrupt";

    /// <summary>Resource order of the v0 format (an index array), frozen for migration.</summary>
    private static readonly string[] V0Resources = ["iron", "copper", "silver", "gold", "crystal", "plasma"];

    private JsonObject _raw = new();
    private bool _mainValid; // false while save.json is missing or corrupt: don't back it up over a good .bak

    public ISaveStorage Storage { get; } = storage;

    /// <summary>Version of the file that was loaded (0 = migrated v0, -1 = nothing loaded).</summary>
    public int LoadedVersion { get; private set; } = -1;
    public bool RecoveredFromBackup { get; private set; }

    /// <summary>Problems found by the last load or save (shown in the console; the game carries on).</summary>
    public List<string> Warnings { get; } = new();

    /// <summary>Loads save.json (or its .bak) into the given state, which is cleared first. Never throws.</summary>
    public void Load(GameConfig config, Inventory bank, UpgradeLevels upgrades, GameSettings settings)
    {
        Warnings.Clear();
        RecoveredFromBackup = false;
        LoadedVersion = -1;
        _mainValid = false;
        _raw = new JsonObject();
        bank.Clear();
        upgrades.Clear();
        settings.Clear();

        var mainBroken = false;
        foreach (var name in new[] { FileName, BackupName })
        {
            string? text;
            try
            {
                text = Storage.Read(name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Warnings.Add($"{name}: can't read ({e.Message})");
                mainBroken |= name == FileName;
                continue;
            }
            if (text == null)
                continue;
            if (!TryParse(text, out var root, out var version, out var error))
            {
                Warnings.Add($"{name} is corrupt ({error})");
                mainBroken |= name == FileName;
                continue;
            }
            try
            {
                Apply(root, config, bank, upgrades, settings);
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException or JsonException)
            {
                bank.Clear();
                upgrades.Clear();
                settings.Clear();
                Warnings.Add($"{name} is corrupt ({e.Message})");
                mainBroken |= name == FileName;
                continue;
            }
            _raw = root;
            LoadedVersion = version;
            if (name == BackupName)
            {
                RecoveredFromBackup = true;
                Warnings.Add("restored from save.json.bak");
            }
            _mainValid = name == FileName;
            break;
        }
        if (mainBroken)
            Keep(FileName, CorruptName);
        if (LoadedVersion < 0 && mainBroken)
            Warnings.Add("no usable save or backup: starting a new game");
    }

    /// <summary>Writes the state (backing up the previous good save first). Returns false and records a warning on failure.</summary>
    public bool Save(GameConfig config, Inventory bank, UpgradeLevels upgrades, GameSettings settings)
    {
        try
        {
            var text = Serialize(_raw, config, bank, upgrades, settings);
            if (_mainValid && Storage.Exists(FileName))
                Storage.Copy(FileName, BackupName);
            Storage.WriteAtomic(FileName, text);
            _mainValid = true;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warnings.Add($"save failed: {e.Message}");
            return false;
        }
    }

    // Commit a clean main save before changing the live game.
    // EnterHome's normal autosave then backs up the new state, not the retired playthrough.
    internal bool StartFresh(GameConfig config, GameSettings settings)
    {
        var first = config.Ships.Ships[0].Id;
        var empty = new Inventory(config.Resources.Resources.Count) { SelectedShip = first };
        var raw = new JsonObject();
        if (_raw["settings"] is JsonObject previous)
            raw["settings"] = previous.DeepClone();
        try
        {
            Storage.WriteAtomic(FileName, Serialize(raw, config, empty, new UpgradeLevels(), settings));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warnings.Add($"progress reset failed: {e.Message}");
            return false;
        }
        _raw = raw;
        _mainValid = true;
        LoadedVersion = CurrentVersion;
        RecoveredFromBackup = false;
        return true;
    }

    /// <summary>Deletes the save, its backup and any run snapshot (--reset-save).</summary>
    public void Reset()
    {
        foreach (var name in new[] { FileName, BackupName, FileName + ".tmp", BackupName + ".tmp", RunSnapshot.FileName })
            Storage.Delete(name);
        _raw = new JsonObject();
        _mainValid = false;
    }

    private void Keep(string from, string to)
    {
        try
        {
            if (Storage.Exists(from))
                Storage.Copy(from, to); // keep the broken file for inspection; the next save replaces save.json
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---------------------------------------------------------------- format

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Parses and migrates to the current version. False if the text isn't a usable save.</summary>
    public static bool TryParse(string text, out JsonObject root, out int version, out string error)
    {
        root = new JsonObject();
        version = -1;
        error = "";
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(text, documentOptions: ReadOptions);
        }
        catch (JsonException e)
        {
            error = e.Message;
            return false;
        }
        if (node is not JsonObject obj)
        {
            error = "not a JSON object";
            return false;
        }
        if (obj["version"] is null)
            version = 0;
        else if (Number(obj["version"]) is { } v && v >= 0 && v == Math.Floor(v))
            version = (int)v;
        else
        {
            error = "bad version";
            return false;
        }
        root = version < 1 ? MigrateV0(obj) : obj;
        return true;
    }

    /// <summary>
    /// v0 (the pre-release layout: an index-ordered "inventory" array and flat stats) to v1. Unknown keys are kept.
    /// </summary>
    public static JsonObject MigrateV0(JsonObject v0)
    {
        var v1 = new JsonObject { ["version"] = 1 };
        var resources = new JsonObject();
        if (v0["inventory"] is JsonArray inventory)
            for (var i = 0; i < inventory.Count && i < V0Resources.Length; i++)
                resources[V0Resources[i]] = (long)(Number(inventory[i]) ?? 0);
        v1["resources"] = resources;
        var stats = new JsonObject();
        foreach (var key in new[] { "roundsPlayed", "roundsSurvived", "bestSeconds", "totalOre" })
            if (Number(v0[key]) is { } value)
                stats[key] = value;
        v1["stats"] = stats;
        var settings = new JsonObject();
        if (v0["musicMuted"] is JsonValue muted && muted.TryGetValue<bool>(out var m))
            settings["musicMuted"] = m;
        v1["settings"] = settings;
        foreach (var (key, value) in v0)
            if (key is not ("inventory" or "roundsPlayed" or "roundsSurvived" or "bestSeconds" or "totalOre" or "musicMuted"))
                v1[key] = value?.DeepClone();
        return v1;
    }

    private static void Apply(JsonObject root, GameConfig config, Inventory bank, UpgradeLevels upgrades, GameSettings settings)
    {
        var resources = config.Resources.Resources;
        void AddReserve(JsonObject amounts)
        {
            for (var i = 0; i < resources.Count && i < bank.Amounts.Length; i++)
            {
                var amount = (int)Math.Clamp(Number(amounts[resources[i].Id]) ?? 0, 0, int.MaxValue);
                bank.Amounts[i] += Math.Min(amount, int.MaxValue - bank.Amounts[i]);
            }
        }
        // Older saves put Pocket in "resources" and other ships in "banks". Carry over even
        // excess Ore without awarding it again as a delivery or a lifetime pickup.
        if (root["resources"] is JsonObject amounts)
            AddReserve(amounts);
        if (root["banks"] is JsonObject banks)
        {
            foreach (var (id, value) in banks.ToList())
            {
                if (value is not JsonObject shipBank)
                    continue;
                if (id != config.Ships.Ships[0].Id)
                    AddReserve(shipBank);
                // Only unknown keys should round-trip here. Known Ore is saved once in "resources".
                foreach (var resource in resources)
                    shipBank.Remove(resource.Id);
                if (shipBank.Count == 0)
                    banks.Remove(id);
            }
            if (banks.Count == 0)
                root.Remove("banks");
        }
        bank.Modules = ModuleInventory.Read(root["modules"] as JsonObject, config);
        bank.Visitor = TraderVisit.Read(root["visitor"] as JsonObject);
        if (root["upgrades"] is JsonObject levels)
            foreach (var (id, value) in levels)
                upgrades[id] = (int)Math.Clamp(Number(value) ?? 0, 0, 1000);
        // Keep already used features and exact socket positions on pre-expansion saves.
        if (root["holdFacilities"] == null)
        {
            if (bank.Visitor != null)
                upgrades[Facilities.Exchange] = 1;
            if (upgrades.Owned(config.Fleet).Any())
                upgrades[Facilities.Hangar] = 1;
            if (config.Ships.Ships.Any(ship => upgrades.Owned(ship.PaintTree).Any()))
                upgrades[Facilities.Livery] = 1;
            if (config.Ships.Ships.Any(ship => ship.View.Upgrades.Masteries.Any(m => upgrades[m.Id] > 0)))
                upgrades[Facilities.Academy] = 1;
            foreach (var id in Facilities.All)
                if (bank.Modules.Fitted(Modules.Hold).Any(f => f.Mask >= 1 << Facilities.Slots(upgrades)))
                    upgrades[id] = 1;
        }
        bank.Modules.HoldSlots = Facilities.Slots(upgrades);
        if (root["stats"] is JsonObject stats)
        {
            int Int(string key) => (int)Math.Clamp(Number(stats[key]) ?? 0, 0, int.MaxValue);
            bank.RoundsPlayed = Int("roundsPlayed");
            bank.RoundsSurvived = Int("roundsSurvived");
            bank.RoundsReturned = Int("roundsReturned");
            bank.RoundsDied = Int("roundsDied");
            bank.BestLevel = Int("bestLevel");
            bank.MotherlodesCracked = Int("motherlodesCracked");
            bank.BestSeconds = (float)Math.Max(0, Number(stats["bestSeconds"]) ?? 0);
            bank.TotalOre = (long)Math.Max(0, Number(stats["totalOre"]) ?? 0);
            bank.RoundsBySector.Clear();
            if (stats["roundsBySector"] is JsonObject bySector)
                foreach (var (id, value) in bySector)
                    if (Number(value) is { } n && n > 0)
                        bank.RoundsBySector[id] = (int)Math.Min(n, int.MaxValue);
            bank.FeatMethods.Clear();
            if (stats["featMethods"] is JsonObject methods)
                foreach (var (id, value) in methods)
                    if (Number(value) is { } mask && mask is >= 1 and <= 7)
                        bank.FeatMethods[id] = (int)mask;
            // A completed method on an older save guarantees at least one 100 Ore shipment.
            var freightCredit = bank.FeatMethods.Remove("hauler") ? 100 : 0;
            bank.HaulerDelivered = Math.Clamp(Int("haulerDelivered"), freightCredit, PocketSpaceGame.HaulerGoal);
            bank.ClearedRisk.Clear();
            if (stats["clearedRisk"] is JsonObject clearances)
                foreach (var (id, value) in clearances)
                    if (Number(value) is { } rank && rank is >= 1 and <= 3)
                        bank.ClearedRisk[id] = (int)rank;
            bank.WinsByShip.Clear();
            if (stats["winsByShip"] is JsonObject byShip)
                foreach (var (id, value) in byShip)
                    if (Number(value) is { } n && n > 0)
                        bank.WinsByShip[id] = (int)Math.Min(n, int.MaxValue);
            if (stats["oreByType"] is JsonObject byType)
                for (var i = 0; i < resources.Count && i < bank.LifetimeOre.Length; i++)
                    bank.LifetimeOre[i] = (long)Math.Max(0, Number(byType[resources[i].Id]) ?? 0);
        }
        if (root["ships"] is JsonObject ships)
        {
            // How many are unlocked and which one is flown (a ship that's gone or locked falls back to the first)
            bank.ShipsUnlocked = (int)Math.Clamp(Number(ships["unlocked"]) ?? 1, 1, 1000);
            bank.SelectedShip = ships["selected"] is JsonValue sel && sel.TryGetValue<string>(out var id) ? id : "";
            if (ships["lostHulls"] is JsonArray lost)
                foreach (var node in lost)
                    if (node is JsonValue value && value.TryGetValue<string>(out var hull) && hull != config.Ships.Ships[0].Id)
                        bank.LostHulls.Add(hull);
            bank.Wearing.Clear();
            if (ships["paint"] is JsonObject paint)
                foreach (var (ship, value) in paint)
                    if (value is JsonObject slots)
                    {
                        var worn = new Dictionary<string, string>();
                        foreach (var (slot, node) in slots)
                            if (node is JsonValue v && v.TryGetValue<string>(out var nodeId) && nodeId.Length > 0)
                                worn[slot] = nodeId;
                        bank.Wearing[ship] = worn;
                    }
        }
        bank.Hold.Load(root["holdProgress"] as JsonObject, bank, config);
        if (root["settings"] is JsonObject s)
        {
            float? Volume(string key) => Number(s[key]) is { } v ? Math.Clamp((float)v, 0f, 1f) : null;
            bool? Flag(string key) => s[key] is JsonValue j && j.TryGetValue<bool>(out var b) ? b : null;
            settings.Master = Volume("master");
            settings.Music = Volume("music");
            settings.Sfx = Volume("sfx");
            settings.MusicMuted = Flag("musicMuted");
            settings.Crt = Flag("crt");
            settings.ShowFps = Flag("showFps");
            settings.Parallax = Flag("parallax");
            settings.ScreenShake = Flag("screenShake");
            settings.AutoFire = Flag("autoFire");
            settings.ReduceFlashes = Flag("reduceFlashes");
            settings.Haptics = Flag("haptics");
            settings.SecondScreen = Flag("secondScreen");
            settings.Controls = s["controls"] is JsonValue c && c.TryGetValue<string>(out var scheme)
                && Enum.TryParse<ControlScheme>(scheme, ignoreCase: true, out var parsed)
                    ? parsed
                    : null;
            settings.ControllerType = s["controllerType"] is JsonValue ct && ct.TryGetValue<string>(out var type)
                && Enum.TryParse<ControllerType>(type, ignoreCase: true, out var parsedType) && Enum.IsDefined(parsedType)
                    ? parsedType
                    : null;
            settings.TextSize = s["textSize"] is JsonValue t && t.TryGetValue<string>(out var size)
                && Enum.TryParse<TextSize>(size, ignoreCase: true, out var parsedSize) && Enum.IsDefined(parsedSize)
                    ? parsedSize
                    : null;
            settings.StickSize = s["stickSize"] is JsonValue k && k.TryGetValue<string>(out var stick)
                && Enum.TryParse<StickSize>(stick, ignoreCase: true, out var parsedStick) && Enum.IsDefined(parsedStick)
                    ? parsedStick
                    : null;
            settings.PlayArea = s["playArea"] is JsonValue pa && pa.TryGetValue<string>(out var area)
                && Enum.TryParse<PlayArea>(area, ignoreCase: true, out var parsedArea) && Enum.IsDefined(parsedArea)
                    ? parsedArea
                    : null;
            // The same save can move between devices. Keep valid caps even when this host can't offer them.
            settings.FrameRate = Number(s["frameRate"]) is { } rate &&
                (FrameRates.Choices.Contains((int)rate) || FrameRates.IPhone.Contains((int)rate)) ? (int)rate : null;
            settings.HideControlsHint = Flag("hideControlsHint");
            if (s["padBindings"] is JsonObject pad)
            {
                // Read into a copy and keep it only if it's consistent (no button on two actions, Shoot / Leave bound)
                var read = new PadBindings();
                foreach (var action in Enum.GetValues<PadAction>())
                    if (pad[action.ToString().ToLowerInvariant()] is JsonValue v && v.TryGetValue<string>(out var name)
                        && PadBindings.Parse(name, out var button) && (button != PadButton.None || PadBindings.CanBeNone(action)))
                        read[action] = button;
                var buttons = Enum.GetValues<PadAction>().Select(a => read[a]).Where(b => b != PadButton.None).ToList();
                if (buttons.Distinct().Count() == buttons.Count)
                    settings.Pad.CopyFrom(read);
            }
        }
    }

    /// <summary>The save as JSON: the loaded document with the known fields replaced (unknown keys survive).</summary>
    public static string Serialize(JsonObject raw, GameConfig config, Inventory bank, UpgradeLevels upgrades, GameSettings settings)
    {
        var root = (JsonObject)raw.DeepClone();
        root["version"] = CurrentVersion;
        var resources = config.Resources.Resources;

        var amounts = root["resources"] as JsonObject ?? new JsonObject();
        for (var i = 0; i < resources.Count && i < bank.Amounts.Length; i++)
            amounts[resources[i].Id] = bank.Amounts[i];
        root["resources"] = amounts;

        var levels = new JsonObject();
        foreach (var (id, level) in upgrades.All.OrderBy(p => p.Key, StringComparer.Ordinal))
            levels[id] = level;
        root["modules"] = bank.Modules.Write();
        root["holdFacilities"] = true;
        root["holdProgress"] = bank.Hold.Write(bank.Modules);
        root["visitor"] = bank.Visitor?.Write();
        root["upgrades"] = levels;

        var stats = root["stats"] as JsonObject ?? new JsonObject();
        stats["roundsPlayed"] = bank.RoundsPlayed;
        stats["roundsSurvived"] = bank.RoundsSurvived;
        stats["roundsReturned"] = bank.RoundsReturned;
        stats["roundsDied"] = bank.RoundsDied;
        stats["bestLevel"] = bank.BestLevel;
        stats["motherlodesCracked"] = bank.MotherlodesCracked;
        stats["bestSeconds"] = Math.Round((double)bank.BestSeconds, 2);
        stats["totalOre"] = bank.TotalOre;
        var byType = stats["oreByType"] as JsonObject ?? new JsonObject();
        for (var i = 0; i < resources.Count && i < bank.LifetimeOre.Length; i++)
            byType[resources[i].Id] = bank.LifetimeOre[i];
        stats["oreByType"] = byType;
        var bySector = new JsonObject();
        foreach (var (id, rounds) in bank.RoundsBySector.OrderBy(p => p.Key, StringComparer.Ordinal))
            bySector[id] = rounds;
        stats["roundsBySector"] = bySector;
        var byShip = new JsonObject();
        foreach (var (id, wins) in bank.WinsByShip.OrderBy(p => p.Key, StringComparer.Ordinal))
            byShip[id] = wins;
        stats["winsByShip"] = byShip;
        var clearances = new JsonObject();
        foreach (var (id, rank) in bank.ClearedRisk.OrderBy(p => p.Key, StringComparer.Ordinal))
            clearances[id] = rank;
        stats["clearedRisk"] = clearances;
        var methods = new JsonObject();
        foreach (var (id, mask) in bank.FeatMethods.OrderBy(p => p.Key, StringComparer.Ordinal))
            methods[id] = mask;
        stats["featMethods"] = methods;
        stats["haulerDelivered"] = bank.HaulerDelivered;
        root["stats"] = stats;

        var ships = root["ships"] as JsonObject ?? new JsonObject();
        ships["unlocked"] = Math.Max(1, bank.ShipsUnlocked);
        ships["selected"] = bank.SelectedShip;
        var lost = new JsonArray();
        foreach (var id in bank.LostHulls.Order(StringComparer.Ordinal))
            lost.Add((JsonNode?)JsonValue.Create(id));
        ships["lostHulls"] = lost;
        var paintWorn = new JsonObject();
        foreach (var (ship, worn) in bank.Wearing.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var slots = new JsonObject();
            foreach (var (slot, node) in worn.OrderBy(p => p.Key, StringComparer.Ordinal))
                slots[slot] = node;
            paintWorn[ship] = slots;
        }
        ships["paint"] = paintWorn;
        root["ships"] = ships;

        var s = root["settings"] as JsonObject ?? new JsonObject();
        void Set(string key, JsonNode? value)
        {
            if (value == null)
                s.Remove(key);
            else
                s[key] = value;
        }
        Set("master", settings.Master is { } master ? Math.Round((double)master, 3) : null);
        Set("music", settings.Music is { } music ? Math.Round((double)music, 3) : null);
        Set("sfx", settings.Sfx is { } sfx ? Math.Round((double)sfx, 3) : null);
        Set("musicMuted", settings.MusicMuted is { } muted ? muted : null);
        Set("crt", settings.Crt is { } crt ? crt : null);
        Set("showFps", settings.ShowFps is { } fps ? fps : null);
        Set("parallax", settings.Parallax is { } parallax ? parallax : null);
        Set("screenShake", settings.ScreenShake is { } shake ? shake : null);
        Set("autoFire", settings.AutoFire is { } autoFire ? autoFire : null);
        Set("reduceFlashes", settings.ReduceFlashes is { } flashes ? flashes : null);
        Set("haptics", settings.Haptics is { } haptics ? haptics : null);
        Set("secondScreen", settings.SecondScreen is { } second ? second : null);
        Set("controls", settings.Controls is { } controls ? controls.ToString().ToLowerInvariant() : null);
        Set("controllerType", settings.ControllerType?.ToString().ToLowerInvariant());
        Set("textSize", settings.TextSize is { } size ? size.ToString().ToLowerInvariant() : null);
        Set("stickSize", settings.StickSize is { } stick ? stick.ToString().ToLowerInvariant() : null);
        Set("playArea", settings.PlayArea is { } playArea ? playArea.ToString().ToLowerInvariant() : null);
        Set("frameRate", settings.FrameRate is { } rate ? rate : null);
        Set("hideControlsHint", settings.HideControlsHint is { } hide ? hide : null);
        JsonObject? padNode = null;
        if (!settings.Pad.IsDefault)
        {
            padNode = new JsonObject();
            foreach (var action in Enum.GetValues<PadAction>())
                padNode[action.ToString().ToLowerInvariant()] = settings.Pad[action].ToString().ToLowerInvariant();
        }
        Set("padBindings", padNode);
        root["settings"] = s;

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
            root.WriteTo(writer);
        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    private static double? Number(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;
        // Parsed values convert freely; values built in code (migration) only to their own type
        if (value.TryGetValue<double>(out var d))
            return double.IsFinite(d) ? d : null;
        if (value.TryGetValue<long>(out var l))
            return l;
        if (value.TryGetValue<int>(out var i))
            return i;
        if (value.TryGetValue<float>(out var f))
            return float.IsFinite(f) ? f : null;
        if (value.TryGetValue<string>(out var text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
            return d;
        return null;
    }
}
