using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace BatLedColours.Core;

/// <summary>One LED output: a port on a controller, the button it lights, its colour channel and its input codes.</summary>
public sealed class PortRow
{
    public string ControllerId { get; init; } = "";
    public string ControllerName { get; init; } = "";
    public string ControllerType { get; init; } = "";
    public int Number { get; init; }
    public string Label { get; set; } = "";
    public string Type { get; set; } = "";
    public string InputCodes { get; set; } = "";
}

/// <summary>
/// Reads and changes LEDBlinkyInputMap.xml, the file LEDBlinky's configuration wizard writes: for each LED
/// controller, which button each port lights (its label), which colour channel it is (R, G, B, or blank for a
/// single-colour LED) and the input codes LEDBlinky matches against a game's controls.
/// <code>
/// &lt;dat&gt;
///   &lt;meta&gt;...&lt;/meta&gt;
///   &lt;ledController type="6" id="1" name="iPACUltimateIO"&gt;
///     &lt;port number="1" label="P1B1" type="R" inputCodes="KEYCODE_LCONTROL"/&gt;
///   &lt;/ledController&gt;
/// &lt;/dat&gt;
/// </code>
/// Only the label, type and inputCodes attributes of existing ports are changed; everything else stays as it was.
/// </summary>
public sealed class InputMapFile
{
    readonly XDocument _doc;
    readonly bool _hadBom;

    InputMapFile(XDocument doc, bool hadBom)
    {
        _doc = doc;
        _hadBom = hadBom;
    }

    public static InputMapFile Parse(string xml, bool hadBom = false)
    {
        var doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
        if (doc.Root == null) throw new InvalidDataException("The input map is empty.");
        return new InputMapFile(doc, hadBom);
    }

    public static InputMapFile Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        using var ms = new MemoryStream(bytes);
        using var reader = new StreamReader(ms, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return Parse(reader.ReadToEnd(), bom);
    }

    static string Attr(XElement e, string name) => (string?)e.Attribute(name) ?? "";

    IEnumerable<XElement> Controllers => _doc.Root!.Elements("ledController");

    public IReadOnlyList<(string Id, string Name, string Type)> ControllerList =>
        Controllers.Select(c => (Attr(c, "id"), Attr(c, "name"), Attr(c, "type"))).ToList();

    public List<PortRow> Ports() =>
        Controllers.SelectMany(c => c.Elements("port").Select(p => new PortRow
        {
            ControllerId = Attr(c, "id"),
            ControllerName = Attr(c, "name"),
            ControllerType = Attr(c, "type"),
            Number = int.TryParse(Attr(p, "number"), out var n) ? n : 0,
            Label = Attr(p, "label"),
            Type = Attr(p, "type"),
            InputCodes = Attr(p, "inputCodes"),
        })).ToList();

    XElement? FindPort(string controllerId, int number) =>
        Controllers.Where(c => Attr(c, "id") == controllerId)
            .SelectMany(c => c.Elements("port"))
            .FirstOrDefault(p => Attr(p, "number") == number.ToString());

    /// <summary>Writes back the label, type and input codes of every given port. Returns how many changed.</summary>
    public int Apply(IEnumerable<PortRow> rows)
    {
        int changed = 0;
        foreach (var r in rows)
        {
            var p = FindPort(r.ControllerId, r.Number);
            if (p == null) continue;
            changed += Set(p, "label", (r.Label ?? "").Trim());
            changed += Set(p, "type", (r.Type ?? "").Trim().ToUpperInvariant());
            changed += Set(p, "inputCodes", (r.InputCodes ?? "").Trim());
        }
        return changed;
    }

    static int Set(XElement e, string name, string value)
    {
        if (Attr(e, name) == value && e.Attribute(name) != null) return 0;
        e.SetAttributeValue(name, value);
        return 1;
    }

    public string ToXml()
    {
        var sb = new StringBuilder();
        if (_doc.Declaration != null) sb.Append(_doc.Declaration).Append("\r\n");
        var body = new StringBuilder();
        foreach (var node in _doc.Nodes()) body.Append(node.ToString(SaveOptions.DisableFormatting));
        sb.Append(body.ToString().TrimStart('\r', '\n').Replace("\" />", "\"/>").Replace("&gt;", ">"));
        if (!sb.ToString().EndsWith("\n")) sb.Append("\r\n");
        return sb.ToString();
    }

    /// <summary>Saves with a backup first and a write that can't leave half a file, like the controls file.</summary>
    public string? Save(string path, string backupDir)
    {
        var text = ToXml();
        Parse(text);
        string? backup = File.Exists(path) ? Backup.Make(path, backupDir) : null;
        var temp = path + ".saving";
        File.WriteAllText(temp, text, new UTF8Encoding(_hadBom));
        File.Move(temp, path, overwrite: true);
        return backup;
    }

    /// <summary>
    /// Problems worth showing before saving: the same label with different input codes (the red, green and blue
    /// ports of one button should match), and the same input codes on two different buttons.
    /// </summary>
    public static List<string> Check(IEnumerable<PortRow> rows)
    {
        var list = rows.Where(r => r.Label.Trim().Length > 0).ToList();
        var problems = new List<string>();
        foreach (var g in list.GroupBy(r => r.Label.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var codes = g.Select(r => r.InputCodes.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (codes.Count > 1)
                problems.Add($"{g.Key}: its ports have different input codes ({string.Join(", ", codes.Select(c => c.Length == 0 ? "none" : c))}).");
            var types = g.Select(r => r.Type.Trim().ToUpperInvariant()).Where(t => t.Length > 0).ToList();
            var dupTypes = types.GroupBy(t => t).Where(t => t.Count() > 1).Select(t => t.Key).ToList();
            if (dupTypes.Count > 0) problems.Add($"{g.Key}: more than one {string.Join("/", dupTypes)} port.");
        }
        foreach (var g in list.Where(r => r.InputCodes.Trim().Length > 0)
                     .GroupBy(r => r.InputCodes.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var labels = g.Select(r => r.Label.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (labels.Count > 1) problems.Add($"{g.Key} is on more than one button: {string.Join(", ", labels)}.");
        }
        return problems;
    }
}

/// <summary>Turns a key the user presses into the MAME-style input code LEDBlinky uses.</summary>
public static class KeyNames
{
    static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LeftCtrl"] = "LCONTROL", ["RightCtrl"] = "RCONTROL",
        ["LeftAlt"] = "LALT", ["RightAlt"] = "RALT",
        ["LeftShift"] = "LSHIFT", ["RightShift"] = "RSHIFT",
        ["LWin"] = "LWIN", ["RWin"] = "RWIN", ["Apps"] = "MENU",
        ["Space"] = "SPACE", ["Return"] = "ENTER", ["Enter"] = "ENTER", ["Escape"] = "ESC", ["Tab"] = "TAB",
        ["Back"] = "BACKSPACE", ["Insert"] = "INSERT", ["Delete"] = "DEL", ["Home"] = "HOME", ["End"] = "END",
        ["PageUp"] = "PGUP", ["Prior"] = "PGUP", ["PageDown"] = "PGDN", ["Next"] = "PGDN",
        ["Up"] = "UP", ["Down"] = "DOWN", ["Left"] = "LEFT", ["Right"] = "RIGHT",
        ["OemMinus"] = "MINUS", ["OemPlus"] = "EQUALS", ["OemOpenBrackets"] = "OPENBRACE", ["Oem4"] = "OPENBRACE",
        ["OemCloseBrackets"] = "CLOSEBRACE", ["Oem6"] = "CLOSEBRACE", ["OemSemicolon"] = "COLON", ["Oem1"] = "COLON",
        ["OemQuotes"] = "QUOTE", ["Oem7"] = "QUOTE", ["OemPipe"] = "BACKSLASH", ["Oem5"] = "BACKSLASH",
        ["OemBackslash"] = "BACKSLASH2", ["Oem102"] = "BACKSLASH2",
        ["OemComma"] = "COMMA", ["OemPeriod"] = "STOP", ["OemQuestion"] = "SLASH", ["Oem2"] = "SLASH",
        ["OemTilde"] = "TILDE", ["Oem3"] = "TILDE", ["Oem8"] = "TILDE",
        ["Multiply"] = "ASTERISK", ["Add"] = "PLUS_PAD", ["Subtract"] = "MINUS_PAD", ["Divide"] = "SLASH_PAD",
        ["Decimal"] = "DEL_PAD", ["Scroll"] = "SCRLOCK", ["NumLock"] = "NUMLOCK", ["Capital"] = "CAPSLOCK",
        ["CapsLock"] = "CAPSLOCK", ["Pause"] = "PAUSE", ["PrintScreen"] = "PRTSCR", ["Snapshot"] = "PRTSCR",
    };

    /// <summary>
    /// The input code for a key, from its Windows name (A, D1, NumPad3, LeftCtrl, F5...), such as KEYCODE_A,
    /// KEYCODE_1, KEYCODE_3_PAD or KEYCODE_LCONTROL. Null for keys LEDBlinky has no name for.
    /// </summary>
    public static string? ToInputCode(string keyName)
    {
        if (string.IsNullOrWhiteSpace(keyName)) return null;
        var k = keyName.Trim();
        if (k.Length == 1 && char.IsLetter(k[0])) return "KEYCODE_" + char.ToUpperInvariant(k[0]);
        if (k.Length == 2 && k[0] == 'D' && char.IsDigit(k[1])) return "KEYCODE_" + k[1];
        if (k.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase) && k.Length == 7 && char.IsDigit(k[6]))
            return "KEYCODE_" + k[6] + "_PAD";
        if (k.Length >= 2 && k[0] == 'F' && int.TryParse(k[1..], out var f) && f is >= 1 and <= 15) return "KEYCODE_F" + f;
        return Map.TryGetValue(k, out var v) ? "KEYCODE_" + v : null;
    }

    /// <summary>The usual labels, offered as suggestions when naming a port.</summary>
    public static IReadOnlyList<string> SuggestedLabels { get; } = BuildLabels();

    static List<string> BuildLabels()
    {
        var list = new List<string>();
        for (int p = 1; p <= 4; p++)
        {
            for (int b = 1; b <= 10; b++) list.Add($"P{p}B{b}");
            list.Add($"P{p}START");
            list.Add($"P{p}COIN");
        }
        list.AddRange(new[] { "SELECT", "EXIT", "PAUSE", "CONFIGURE", "MENU", "TRACKBALL", "SPINNER", "JOYSTICK" });
        return list;
    }
}
