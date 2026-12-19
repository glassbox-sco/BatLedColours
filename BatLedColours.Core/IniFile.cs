using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BatLedColours.Core;

/// <summary>
/// A Windows .ini file (LEDBlinky's Settings.ini) that is changed one value at a time and otherwise kept exactly
/// as it was: comments, order, blank lines, line endings and encoding. LEDBlinky writes it in the Windows code
/// page rather than UTF-8, so it is read and written byte for byte (Latin-1), never re-encoded.
/// </summary>
public sealed class IniFile
{
    static readonly Encoding Bytes = Encoding.Latin1;

    readonly List<string> _lines;
    readonly string _newline;
    readonly bool _endsWithNewline;

    IniFile(List<string> lines, string newline, bool endsWithNewline)
    {
        _lines = lines;
        _newline = newline;
        _endsWithNewline = endsWithNewline;
    }

    public static IniFile Parse(string text)
    {
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        bool ends = text.EndsWith("\n");
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (ends && lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return new IniFile(lines, newline, ends);
    }

    public static IniFile Load(string path) => Parse(Bytes.GetString(File.ReadAllBytes(path)));

    static bool IsSection(string line, out string name)
    {
        var t = line.Trim();
        name = t.Length > 2 && t[0] == '[' && t[^1] == ']' ? t[1..^1].Trim() : "";
        return name.Length > 0;
    }

    /// <summary>
    /// The key's line, or -1. When the key is missing, SectionEnd is where to insert it (-1 if the section is missing too).
    /// </summary>
    (int Line, int SectionEnd) Find(string section, string key)
    {
        int start = -1;
        for (int i = 0; i < _lines.Count && start < 0; i++)
            if (IsSection(_lines[i], out var name) && name.Equals(section, StringComparison.OrdinalIgnoreCase)) start = i;
        if (start < 0) return (-1, -1);

        int next = _lines.Count;
        for (int i = start + 1; i < _lines.Count; i++)
        {
            if (IsSection(_lines[i], out _)) { next = i; break; }
            var eq = _lines[i].IndexOf('=');
            if (eq > 0 && !_lines[i].TrimStart().StartsWith(";") &&
                _lines[i][..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return (i, -1);
        }
        return (-1, LastContent(start, next));
    }

    /// <summary>The line after the section's last non-blank line, so new keys don't land after its blank gap.</summary>
    int LastContent(int sectionStart, int nextSection)
    {
        int last = sectionStart;
        for (int i = sectionStart + 1; i < nextSection; i++)
            if (_lines[i].Trim().Length > 0) last = i;
        return last + 1;
    }

    public string? Get(string section, string key)
    {
        var (line, _) = Find(section, key);
        if (line < 0) return null;
        return _lines[line][(_lines[line].IndexOf('=') + 1)..];
    }

    /// <summary>Sets a value, adding the key (and section) if they are missing. Returns true if anything changed.</summary>
    public bool Set(string section, string key, string value)
    {
        var (line, end) = Find(section, key);
        if (line >= 0)
        {
            var eq = _lines[line].IndexOf('=');
            var updated = _lines[line][..(eq + 1)] + value;
            if (updated == _lines[line]) return false;
            _lines[line] = updated;
            return true;
        }
        if (end >= 0)
        {
            _lines.Insert(end, key + "=" + value);
            return true;
        }
        if (_lines.Count > 0 && _lines[^1].Trim().Length > 0) _lines.Add("");
        _lines.Add("[" + section + "]");
        _lines.Add(key + "=" + value);
        return true;
    }

    public string ToText() => string.Join(_newline, _lines) + (_endsWithNewline ? _newline : "");

    public string? Save(string path, string backupDir)
    {
        string? backup = File.Exists(path) ? Backup.Make(path, backupDir) : null;
        var temp = path + ".saving";
        File.WriteAllBytes(temp, Bytes.GetBytes(ToText()));
        File.Move(temp, path, overwrite: true);
        return backup;
    }
}

/// <summary>A moment LEDBlinky can play an animation at, and where Settings.ini keeps its choice.</summary>
public sealed record AnimationEvent(string Title, string Description, string Section, string Key);

public static class LedBlinkySettings
{
    public const string FileName = "Settings.ini";
    /// <summary>LEDBlinky only plays animations from its lwa folder (its "Install and Config" guide says so).</summary>
    public const string AnimationsFolder = "lwa";

    public static readonly IReadOnlyList<AnimationEvent> Events = new[]
    {
        new AnimationEvent("Front end starts", "Plays once when your front end opens.", "FEOptions", "FEStartLWAFile"),
        new AnimationEvent("Browsing the front end", "Plays while you move around the menus.", "FEOptions", "FELWAFile"),
        new AnimationEvent("A game is selected", "Plays when you land on a game in a list.", "FEOptions", "FEListSelectedLWAFile"),
        new AnimationEvent("Screen saver", "Plays while the front end's screen saver runs.", "FEOptions", "FEScreenSaverLWAFile"),
        new AnimationEvent("Front end quits", "Plays once as the front end closes.", "FEOptions", "FEQuitLWAFile"),
        new AnimationEvent("Game starts", "Plays once as a game launches, before its buttons light.", "GameOptions", "GameStartLWAFile"),
        new AnimationEvent("While playing", "Plays during the game instead of steady button colours.", "GameOptions", "GamePlayLWAFile"),
        new AnimationEvent("Game paused", "Plays while a game is paused.", "GameOptions", "GamePauseLWAFile"),
    };
}
