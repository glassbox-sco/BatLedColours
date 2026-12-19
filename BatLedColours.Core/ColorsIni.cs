using System;
using System.Collections.Generic;
using System.IO;

namespace BatLedColours.Core;

/// <summary>
/// LEDBlinky's Colors.ini: the original cabinet colours for MAME games, one section per ROM, such as
/// <c>[sf2]</c> then <c>P1_BUTTON1=Red</c>. Read only: anything set in LEDBlinkyControls.xml overrides it.
/// </summary>
public sealed class ColorsIni
{
    public const string FileName = "Colors.ini";

    readonly Dictionary<string, Dictionary<string, string>> _games = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _games.Count;

    public static ColorsIni Parse(string text)
    {
        var ini = new ColorsIni();
        Dictionary<string, string>? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
            if (line.StartsWith("[") && line.EndsWith("]"))
            {
                var rom = line[1..^1].Trim();
                if (!ini._games.TryGetValue(rom, out current))
                {
                    current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    ini._games[rom] = current;
                }
                continue;
            }
            var eq = line.IndexOf('=');
            if (current == null || eq <= 0) continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (key.Length > 0) current.TryAdd(ControlNames.Canonical(key), value);
        }
        return ini;
    }

    public static ColorsIni Load(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) return Parse(File.ReadAllText(path));
        }
        catch { /* missing or unreadable: no MAME colours to show */ }
        return new ColorsIni();
    }

    public Dictionary<string, string>? For(string rom) =>
        _games.TryGetValue(rom, out var d) ? new Dictionary<string, string>(d, StringComparer.OrdinalIgnoreCase) : null;
}
