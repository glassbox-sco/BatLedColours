using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace BatLedColours.Core;

/// <summary>
/// A LEDBlinky animation (.lwax): frames, each with a duration and, per LED controller, every port's brightness
/// (Intensity, 0-48) and whether it is on (State). A frame that leaves something out keeps the previous frame's.
/// Controllers are named either by hardware type and id (LedHwType="6" Id="1", matching the input map's
/// ledController type and id) or, in older files, by device name (Device="LEDWiz").
/// </summary>
public sealed class LwaxAnimation
{
    public sealed record Frame(int DurationMs, IReadOnlyDictionary<string, int[]> Intensity, IReadOnlyDictionary<string, int[]> State);

    public List<Frame> Frames { get; } = new();

    /// <summary>The controllers the animation drives, as keys like "6/1" or "LEDWiz/0".</summary>
    public IReadOnlyList<string> Controllers { get; private set; } = Array.Empty<string>();

    public int TotalMs => Frames.Sum(f => f.DurationMs);

    public static string Key(string hwTypeOrDevice, string id) => hwTypeOrDevice.Trim() + "/" + id.Trim();

    static string KeyOf(XElement e)
    {
        var hw = (string?)e.Attribute("LedHwType") ?? (string?)e.Attribute("Device") ?? "";
        return Key(hw, (string?)e.Attribute("Id") ?? "0");
    }

    static int[] Numbers(string? value) =>
        (value ?? "").Split(',').Select(v => int.TryParse(v.Trim(), out var n) ? n : 0).ToArray();

    public static LwaxAnimation Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        var anim = new LwaxAnimation();
        var lastI = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        var lastS = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        var seen = new List<string>();

        foreach (var f in doc.Descendants("Frame"))
        {
            foreach (var i in f.Elements("Intensity")) { var k = KeyOf(i); lastI[k] = Numbers((string?)i.Attribute("Value")); if (!seen.Contains(k)) seen.Add(k); }
            foreach (var s in f.Elements("State")) { var k = KeyOf(s); lastS[k] = Numbers((string?)s.Attribute("Value")); if (!seen.Contains(k)) seen.Add(k); }
            int duration = int.TryParse((string?)f.Attribute("Duration"), out var d) ? Math.Max(d, 10) : 100;
            anim.Frames.Add(new Frame(duration,
                new Dictionary<string, int[]>(lastI, StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, int[]>(lastS, StringComparer.OrdinalIgnoreCase)));
        }
        anim.Controllers = seen;
        return anim;
    }

    public static LwaxAnimation Load(string path) => Parse(File.ReadAllText(path));

    /// <summary>
    /// What each button looks like in one frame, for a preview: button label to red, green, blue (0-48). Ports
    /// come from the user's input map, matched by controller type and id, or by controller name for older files.
    /// A single-colour LED shows as white at its brightness.
    /// </summary>
    public Dictionary<string, (int R, int G, int B)> ButtonColours(int frame, IEnumerable<PortRow> ports)
    {
        var result = new Dictionary<string, (int R, int G, int B)>(StringComparer.OrdinalIgnoreCase);
        if (frame < 0 || frame >= Frames.Count) return result;
        var f = Frames[frame];

        foreach (var p in ports)
        {
            if (p.Label.Length == 0 || p.Number < 1) continue;
            var key = FindKey(f, p);
            if (key == null) continue;
            f.Intensity.TryGetValue(key, out var inten);
            f.State.TryGetValue(key, out var state);
            int idx = p.Number - 1;
            int level = inten != null && idx < inten.Length ? inten[idx] : LedColour.Max;
            bool on = state == null || (idx < state.Length && state[idx] != 0);
            int v = on ? Math.Clamp(level, 0, LedColour.Max) : 0;

            result.TryGetValue(p.Label, out var c);
            result[p.Label] = p.Type.ToUpperInvariant() switch
            {
                "R" => (v, c.G, c.B),
                "G" => (c.R, v, c.B),
                "B" => (c.R, c.G, v),
                _ => (v, v, v),
            };
        }
        return result;
    }

    string? FindKey(Frame f, PortRow p)
    {
        var byType = Key(p.ControllerType, p.ControllerId);
        if (f.Intensity.ContainsKey(byType) || f.State.ContainsKey(byType)) return byType;
        var byName = Key(p.ControllerName, p.ControllerId);
        if (f.Intensity.ContainsKey(byName) || f.State.ContainsKey(byName)) return byName;
        return null;
    }

    /// <summary>True when at least one port of the user's wiring is driven by this animation.</summary>
    public bool Fits(IEnumerable<PortRow> ports) =>
        Frames.Count > 0 && ports.Any(p => p.Label.Length > 0 && FindKey(Frames[0], p) != null);
}

public static class AnimationFiles
{
    /// <summary>Every .lwax and .lwa animation in LEDBlinky's Animations folder (and below), by name.</summary>
    public static List<string> List(string ledBlinkyFolder)
    {
        var dir = Path.Combine(ledBlinkyFolder, LedBlinkySettings.AnimationsFolder);
        var list = new List<string>();
        try
        {
            if (Directory.Exists(dir))
                list.AddRange(Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".lwax", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".lwa", StringComparison.OrdinalIgnoreCase)));
        }
        catch { /* unreadable folder: show what we have */ }
        return list.OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// What Settings.ini stores for a file: its path inside the Animations folder (LEDBlinky's own entries are just
    /// the file name), or the full path for a file elsewhere.
    /// </summary>
    public static string SettingValue(string ledBlinkyFolder, string file)
    {
        var dir = Path.GetFullPath(Path.Combine(ledBlinkyFolder, LedBlinkySettings.AnimationsFolder)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(file);
        return full.StartsWith(dir, StringComparison.OrdinalIgnoreCase) ? full[dir.Length..] : full;
    }

    /// <summary>The file a Settings.ini value points at, if it can be found.</summary>
    public static string? Resolve(string ledBlinkyFolder, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try
        {
            if (Path.IsPathRooted(value)) return File.Exists(value) ? value : null;
            var inAnims = Path.Combine(ledBlinkyFolder, LedBlinkySettings.AnimationsFolder, value);
            if (File.Exists(inAnims)) return inAnims;
            var inRoot = Path.Combine(ledBlinkyFolder, value);
            if (File.Exists(inRoot)) return inRoot;
        }
        catch { /* odd characters in a path: treat as not found */ }
        return null;
    }
}
