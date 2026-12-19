using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BatLedColours.Core;

/// <summary>
/// One LEDBlinky colour. LEDBlinky intensities run from 0 to 48 per channel (see its Color-RGB.ini).
/// </summary>
public sealed record LedColour(string Name, int R, int G, int B)
{
    public const int Max = 48;

    /// <summary>The colour as 0-255 screen values, for drawing a swatch.</summary>
    public (byte R, byte G, byte B) ToScreen() => (Scale(R), Scale(G), Scale(B));

    static byte Scale(int v) => (byte)Math.Clamp((int)Math.Round(Math.Clamp(v, 0, Max) * 255.0 / Max), 0, 255);

    public bool IsOff => R == 0 && G == 0 && B == 0;
}

/// <summary>
/// The named colours LEDBlinky knows, read from its Color-RGB.ini (lines like <c>Red=48,0,0</c>).
/// The reader is lenient: any line of the form name=number,number,number counts, whatever section it is in.
/// </summary>
public sealed class ColourPalette
{
    public const string FileName = "Color-RGB.ini";

    static readonly Regex Line = new(@"^\s*([^=;\[\]#]+?)\s*=\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*$", RegexOptions.Compiled);
    static readonly Regex ValidName = new(@"^[A-Za-z][A-Za-z0-9_]{0,31}$", RegexOptions.Compiled);

    public List<LedColour> Colours { get; } = new();

    /// <summary>True when the colours came from the user's own file rather than the built-in list.</summary>
    public bool FromFile { get; private set; }

    public LedColour? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = name.Trim();
        return Colours.FirstOrDefault(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase));
    }

    public static ColourPalette Parse(string text)
    {
        var p = new ColourPalette { FromFile = true };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var m = Line.Match(raw.TrimEnd('\r'));
            if (!m.Success) continue;
            var name = m.Groups[1].Value.Trim();
            if (!seen.Add(name)) continue;
            p.Colours.Add(new LedColour(name,
                int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value)));
        }
        return p;
    }

    /// <summary>Reads the file if it exists and has colours in it; otherwise returns the built-in list.</summary>
    public static ColourPalette Load(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                var p = Parse(File.ReadAllText(path));
                if (p.Colours.Count > 0) return p;
            }
        }
        catch { /* unreadable file: fall back to the built-in list */ }
        return BuiltIn();
    }

    /// <summary>The usual LEDBlinky colour names, used only when Color-RGB.ini can't be found.</summary>
    public static ColourPalette BuiltIn()
    {
        var p = new ColourPalette { FromFile = false };
        p.Colours.AddRange(new[]
        {
            new LedColour("Red", 48, 0, 0),
            new LedColour("Orange", 48, 16, 0),
            new LedColour("Yellow", 48, 48, 0),
            new LedColour("Green", 0, 48, 0),
            new LedColour("Cyan", 0, 48, 48),
            new LedColour("Blue", 0, 0, 48),
            new LedColour("Purple", 24, 0, 48),
            new LedColour("Magenta", 48, 0, 48),
            new LedColour("White", 48, 48, 48),
            new LedColour("Black", 0, 0, 0),
        });
        return p;
    }

    public static string? ValidateNewName(string name, ColourPalette existing)
    {
        if (!ValidName.IsMatch(name ?? ""))
            return "Use letters, numbers and _ only, starting with a letter (up to 32 characters).";
        if (existing.Find(name) != null) return "There is already a colour called " + name + ".";
        return null;
    }

    /// <summary>
    /// Adds a colour to the end of Color-RGB.ini, keeping everything already in the file. Makes a backup first.
    /// </summary>
    public static void AppendToFile(string path, LedColour colour, string backupDir)
    {
        string existing = File.Exists(path) ? File.ReadAllText(path) : "";
        if (existing.Length > 0) Backup.Make(path, backupDir);

        var sb = new StringBuilder(existing);
        if (existing.Length > 0 && !existing.EndsWith("\n")) sb.Append("\r\n");
        sb.Append(colour.Name).Append('=')
          .Append(Math.Clamp(colour.R, 0, LedColour.Max)).Append(',')
          .Append(Math.Clamp(colour.G, 0, LedColour.Max)).Append(',')
          .Append(Math.Clamp(colour.B, 0, LedColour.Max)).Append("\r\n");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }
}

/// <summary>Timestamped copies of a file before the app changes it, keeping the newest few.</summary>
public static class Backup
{
    public const int Keep = 20;

    public static string Make(string path, string backupDir)
    {
        Directory.CreateDirectory(backupDir);
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
        var target = Path.Combine(backupDir, $"{name}-{stamp}{ext}");
        for (int i = 2; File.Exists(target); i++) target = Path.Combine(backupDir, $"{name}-{stamp}-{i:00}{ext}");
        File.Copy(path, target, overwrite: true);

        try
        {
            var old = new DirectoryInfo(backupDir).GetFiles(name + "-*" + ext)
                .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .Skip(Keep);
            foreach (var f in old) f.Delete();
        }
        catch { /* tidying old backups must never stop a save */ }

        return target;
    }
}
