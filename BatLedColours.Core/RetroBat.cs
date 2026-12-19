using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

namespace BatLedColours.Core;

public sealed record GameEntry(string Rom, string DisplayName);

public sealed record SystemEntry(string System, string Folder, string EmulatorName);

/// <summary>
/// The names BatLedBlinky sends to LEDBlinky. They come from BatLedBlinky's hook config inside RetroBat when it is
/// installed, otherwise from the same defaults BatLedBlinky ships with.
/// </summary>
public sealed class EmulatorNames
{
    public Dictionary<string, string> SystemToEmulator { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mame"] = "MAME",
        ["fbneo"] = "MAME FBNeo",
        ["neogeo"] = "MAME Neo Geo",
        ["cps1"] = "MAME CPS1",
        ["cps2"] = "MAME CPS2",
        ["cps3"] = "MAME CPS3",
        ["naomi"] = "MAME Naomi",
        ["atomiswave"] = "MAME Atomiswave",
        ["model2"] = "MAME Model 2",
        ["model3"] = "MAME Model 3",
    };

    public bool PassSystemAsEmulator { get; private set; } = true;
    public string FallbackEmulator { get; private set; } = "";
    public string RomsFolderName { get; private set; } = "roms";

    /// <summary>Where the config was read from, or null when BatLedBlinky's defaults are in use.</summary>
    public string? Source { get; private set; }

    public static string HookConfigPath(string retroBat) =>
        Path.Combine(retroBat, "emulationstation", ".emulationstation", "scripts", "_ledblinky", "ledblinky-hook.json");

    public static EmulatorNames Load(string? retroBat)
    {
        var names = new EmulatorNames();
        if (string.IsNullOrWhiteSpace(retroBat)) return names;
        var path = HookConfigPath(retroBat);
        try
        {
            if (!File.Exists(path)) return names;
            using var doc = JsonDocument.Parse(File.ReadAllText(path),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            foreach (var prop in root.EnumerateObject())
            {
                if (prop.NameEquals("SystemToEmulator") && prop.Value.ValueKind == JsonValueKind.Object)
                {
                    names.SystemToEmulator.Clear();
                    foreach (var m in prop.Value.EnumerateObject())
                        if (m.Value.ValueKind == JsonValueKind.String) names.SystemToEmulator[m.Name] = m.Value.GetString() ?? "";
                }
                else if (prop.NameEquals("PassSystemAsEmulator") &&
                         prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    names.PassSystemAsEmulator = prop.Value.GetBoolean();
                else if (prop.NameEquals("FallbackEmulator") && prop.Value.ValueKind == JsonValueKind.String)
                    names.FallbackEmulator = prop.Value.GetString() ?? "";
                else if (prop.NameEquals("RomsFolderName") && prop.Value.ValueKind == JsonValueKind.String)
                    names.RomsFolderName = prop.Value.GetString() ?? "roms";
            }
            names.Source = path;
        }
        catch { /* a broken config just means "use the defaults" */ }
        return names;
    }

    /// <summary>The emulator name BatLedBlinky passes to LEDBlinky for a RetroBat system. Same rules as the hook.</summary>
    public string For(string system)
    {
        if (SystemToEmulator.TryGetValue(system, out var mapped) && !string.IsNullOrWhiteSpace(mapped)) return mapped;
        if (PassSystemAsEmulator && system.Length > 0) return system;
        return FallbackEmulator;
    }

    /// <summary>LEDBlinky handles any emulator with MAME in its name as MAME and uses MAME's control data.</summary>
    public static bool IsMameFamily(string emulator) => emulator.Contains("MAME", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Finds the systems and games in a RetroBat roms folder.</summary>
public static class GameScanner
{
    static readonly HashSet<string> SkipExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xml", ".txt", ".cfg", ".ini", ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".mp4", ".mkv", ".avi",
        ".pdf", ".nfo", ".dat", ".sav", ".srm", ".state", ".md", ".db", ".old", ".bak", ".json", ".log", ".ds_store",
        ".sfv", ".md5", ".htm", ".html", ".url"
    };

    static readonly HashSet<string> SkipFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "images", "videos", "media", "manuals", "downloaded_images", "downloaded_videos", "downloaded_media",
        "snap", "snaps", "marquees", "wheel", "boxart", "screenshots", "titles", "fanart", "thumbnails", "covers",
        "logos", "bezels", "music", "saves"
    };

    public static string RomsFolder(string retroBat, EmulatorNames names) =>
        Path.Combine(retroBat, string.IsNullOrWhiteSpace(names.RomsFolderName) ? "roms" : names.RomsFolderName);

    public static IReadOnlyList<SystemEntry> ListSystems(string romsFolder, EmulatorNames names)
    {
        var list = new List<SystemEntry>();
        if (!Directory.Exists(romsFolder)) return list;
        foreach (var dir in SafeDirs(romsFolder).OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
        {
            var system = Path.GetFileName(dir);
            if (system.StartsWith(".") || system.StartsWith("_")) continue;
            if (!HasAnyGame(dir)) continue;
            list.Add(new SystemEntry(system, dir, names.For(system)));
        }
        return list;
    }

    static bool HasAnyGame(string dir) =>
        SafeFiles(dir).Any(IsGameFile) || SafeDirs(dir).Any(IsGameFolder);

    static bool IsGameFile(string f)
    {
        var name = Path.GetFileName(f);
        if (name.StartsWith(".") || name.StartsWith("_")) return false;
        return !SkipExtensions.Contains(Path.GetExtension(f));
    }

    static bool IsGameFolder(string d)
    {
        var name = Path.GetFileName(d);
        return !(name.StartsWith(".") || name.StartsWith("_") || SkipFolders.Contains(name));
    }

    /// <summary>
    /// Games in one system folder, by the name LEDBlinky is sent: the file or folder name without its extension.
    /// Display names come from RetroBat's gamelist.xml where there is one.
    /// </summary>
    public static IReadOnlyList<GameEntry> ListGames(string systemFolder)
    {
        var titles = ReadGamelist(systemFolder);
        var roms = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in SafeFiles(systemFolder).Where(IsGameFile)) roms.Add(Path.GetFileNameWithoutExtension(f));
        foreach (var d in SafeDirs(systemFolder).Where(IsGameFolder)) roms.Add(Path.GetFileNameWithoutExtension(d));
        return roms.Where(r => r.Length > 0)
            .Select(r => new GameEntry(r, titles.TryGetValue(r, out var t) ? t : r))
            .ToList();
    }

    public static Dictionary<string, string> ReadGamelist(string systemFolder)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var file = Path.Combine(systemFolder, "gamelist.xml");
        try
        {
            if (!File.Exists(file)) return map;
            var doc = XDocument.Load(file);
            foreach (var g in doc.Descendants("game").Concat(doc.Descendants("folder")))
            {
                var path = ((string?)g.Element("path") ?? "").Trim();
                var name = ((string?)g.Element("name") ?? "").Trim();
                if (path.Length == 0 || name.Length == 0) continue;
                var rom = Path.GetFileNameWithoutExtension(path.TrimEnd('/', '\\').Replace('/', Path.DirectorySeparatorChar));
                if (rom.Length > 0) map.TryAdd(rom, name);
            }
        }
        catch { /* gamelist names are a nicety only */ }
        return map;
    }

    static IEnumerable<string> SafeFiles(string dir)
    {
        try { return Directory.GetFiles(dir); } catch { return Array.Empty<string>(); }
    }

    static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.GetDirectories(dir); } catch { return Array.Empty<string>(); }
    }
}

/// <summary>The cabinet's buttons, in the names LEDBlinky uses for them.</summary>
public static class Layout
{
    public const int ButtonsPerPlayer = 6;

    public static IReadOnlyList<string> PlayerControls(int player)
    {
        var list = new List<string>();
        for (int b = 1; b <= ButtonsPerPlayer; b++) list.Add($"P{player}_BUTTON{b}");
        list.Add($"P{player}_START");
        list.Add($"P{player}_COIN");
        return list;
    }

    public static IReadOnlyList<string> Standard => PlayerControls(1).Concat(PlayerControls(2)).ToList();

    /// <summary>"P2_BUTTON3" becomes "P2_BUTTON3" for player 1 and back, for mirroring layouts.</summary>
    public static string? MirrorName(string control, int toPlayer)
    {
        if (control.Length < 3 || control[0] is not ('P' or 'p') || control[2] != '_' || !char.IsDigit(control[1])) return null;
        return "P" + toPlayer + control.Substring(2);
    }
}
