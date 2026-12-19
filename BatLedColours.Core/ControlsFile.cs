using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BatLedColours.Core;

/// <summary>
/// Reads and changes LEDBlinkyControls.xml, the file LEDBlinky's own Controls Editor saves to.
///
/// The parts this class touches look like this:
/// <code>
/// &lt;dat&gt;
///   &lt;meta&gt;...&lt;/meta&gt;
///   &lt;emulator emuname="snes" emuDesc=""&gt;
///     &lt;controlGroup groupName="smw" voice="" numPlayers="2" alternating="0"&gt;
///       &lt;player number="1"&gt;
///         &lt;control name="P1_BUTTON1" voice="" color="Red" inputCodes="..."/&gt;
///       &lt;/player&gt;
///     &lt;/controlGroup&gt;
///   &lt;/emulator&gt;
///   ...
/// &lt;/dat&gt;
/// </code>
/// Only the <c>color</c> attribute is ever changed on existing controls. Everything else in the file (input codes,
/// voices, front ends, defaults, comments, layout) is kept as it was.
/// </summary>
public sealed class ControlsFile
{
    public const string FileName = "LEDBlinkyControls.xml";
    public const string NewDefaultGroupName = "DEFAULT";

    static readonly Regex PlayerPrefix = new(@"^P(\d+)_", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    readonly XDocument _doc;
    readonly bool _hadBom;

    ControlsFile(XDocument doc, bool hadBom)
    {
        _doc = doc;
        _hadBom = hadBom;
    }

    XElement Root => _doc.Root ?? throw new InvalidDataException("The controls file is empty.");

    public static ControlsFile Parse(string xml, bool hadBom = false)
    {
        var doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
        if (doc.Root == null) throw new InvalidDataException("The controls file has no root element.");
        return new ControlsFile(doc, hadBom);
    }

    public static ControlsFile Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        using var ms = new MemoryStream(bytes);
        using var reader = new StreamReader(ms, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return Parse(reader.ReadToEnd(), bom);
    }

    // ------------------------------------------------------------------ reading

    static string Attr(XElement e, string name) => (string?)e.Attribute(name) ?? "";

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    IEnumerable<XElement> EmulatorElements => Root.Elements("emulator");

    XElement? FindEmulator(string emu) => EmulatorElements.FirstOrDefault(e => Same(Attr(e, "emuname"), emu));

    static XElement? FindGroup(XElement emulator, string group) =>
        emulator.Elements("controlGroup").FirstOrDefault(g => Same(Attr(g, "groupName"), group));

    public IReadOnlyList<string> EmulatorNames =>
        EmulatorElements.Select(e => Attr(e, "emuname")).Where(n => n.Length > 0).ToList();

    public bool HasEmulator(string emu) => FindEmulator(emu) != null;

    public IReadOnlyList<string> GroupNames(string emu)
    {
        var e = FindEmulator(emu);
        return e == null
            ? Array.Empty<string>()
            : e.Elements("controlGroup").Select(g => Attr(g, "groupName")).Where(n => n.Length > 0).ToList();
    }

    /// <summary>
    /// True when new games for this emulator can't get input codes from anywhere, so LEDBlinky won't know which
    /// LED each button is until the emulator has a default layout in the Controls Editor. Never true for MAME.
    /// </summary>
    public bool NeedsDefaultLayout(string emu) =>
        !emu.Trim().Equals("MAME", StringComparison.OrdinalIgnoreCase) && DefaultGroupName(emu) == null;

    public bool HasGroup(string emu, string group)
    {
        var e = FindEmulator(emu);
        return e != null && FindGroup(e, group) != null;
    }

    public static bool IsDefaultName(string groupName)
    {
        var n = groupName.Trim().Trim('<', '>', '[', ']', '(', ')').Trim();
        return n.Equals("default", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The emulator's default group as it is spelled in the file, or null if it has none.</summary>
    public string? DefaultGroupName(string emu) => GroupNames(emu).FirstOrDefault(IsDefaultName);

    /// <summary>Control name to colour, for every control in that group. Empty if the group doesn't exist.</summary>
    public Dictionary<string, string> GetColours(string emu, string group)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var e = FindEmulator(emu);
        var g = e == null ? null : FindGroup(e, group);
        if (g == null) return result;
        foreach (var c in g.Descendants("control"))
        {
            var name = Attr(c, "name");
            if (name.Length == 0 || result.ContainsKey(name)) continue;
            result[name] = Attr(c, "color");
        }
        return result;
    }

    /// <summary>Every group of one emulator, with its colours, in one pass (fast for big MAME lists).</summary>
    public Dictionary<string, Dictionary<string, string>> AllGroups(string emu)
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var e = FindEmulator(emu);
        if (e == null) return result;
        foreach (var g in e.Elements("controlGroup"))
        {
            var name = Attr(g, "groupName");
            if (name.Length == 0 || result.ContainsKey(name)) continue;
            var colours = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in g.Descendants("control"))
            {
                var cn = Attr(c, "name");
                if (cn.Length > 0) colours.TryAdd(cn, Attr(c, "color"));
            }
            result[name] = colours;
        }
        return result;
    }

    /// <summary>
    /// The colours LEDBlinky will use for a game: the game's own group if it has one, otherwise the emulator's
    /// default group. <paramref name="isOwn"/> says which.
    /// </summary>
    public Dictionary<string, string> GetEffectiveColours(string emu, string game, out bool isOwn)
    {
        isOwn = HasGroup(emu, game);
        if (isOwn) return GetColours(emu, game);
        var def = DefaultGroupName(emu);
        return def == null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : GetColours(emu, def);
    }

    // ------------------------------------------------------------------ changing

    /// <summary>
    /// Sets colours for one game (or the default group). A null colour means "this control isn't used in this game"
    /// and removes the control from the group. A group that doesn't exist yet is made by copying the emulator's
    /// default group, so its input codes come along.
    /// </summary>
    public void SetColours(string emu, string group, IReadOnlyDictionary<string, string?> colours, string? voice = null)
    {
        if (string.IsNullOrWhiteSpace(emu)) throw new ArgumentException("No emulator name.");
        if (string.IsNullOrWhiteSpace(group)) throw new ArgumentException("No game name.");

        var emulator = FindEmulator(emu) ?? AddEmulator(emu.Trim());
        var g = FindGroup(emulator, group) ?? AddGroup(emulator, group.Trim(), voice);

        foreach (var (control, colour) in colours)
        {
            if (string.IsNullOrWhiteSpace(control)) continue;
            var existing = g.Descendants("control").Where(c => Same(Attr(c, "name"), control)).ToList();

            if (colour == null)
            {
                foreach (var c in existing) RemoveWithIndent(c);
                continue;
            }

            if (existing.Count > 0)
            {
                foreach (var c in existing) c.SetAttributeValue("color", colour);
                continue;
            }

            var player = PlayerFor(g, control);
            var el = new XElement("control",
                new XAttribute("name", control),
                new XAttribute("voice", ""),
                new XAttribute("color", colour),
                new XAttribute("inputCodes", FindInputCodes(emulator, control)));
            AppendIndented(player, el);
        }

        RemoveEmptyPlayers(g);
    }

    /// <summary>Removes a game's own colours, so LEDBlinky goes back to the emulator default for it.</summary>
    public bool RemoveGroup(string emu, string group)
    {
        var e = FindEmulator(emu);
        var g = e == null ? null : FindGroup(e, group);
        if (g == null) return false;
        RemoveWithIndent(g);
        return true;
    }

    XElement AddEmulator(string emu)
    {
        var el = new XElement("emulator", new XAttribute("emuname", emu), new XAttribute("emuDesc", ""));
        var after = EmulatorElements.LastOrDefault() ?? Root.Element("meta");
        if (after != null)
        {
            after.AddAfterSelf(el);
            el.AddBeforeSelf(new XText(IndentBefore(after)));
        }
        else
        {
            AppendIndented(Root, el);
        }
        return el;
    }

    XElement AddGroup(XElement emulator, string group, string? voice)
    {
        // Only the default is copied: copying another game would quietly give this one that game's colours.
        var template = emulator.Elements("controlGroup").FirstOrDefault(g => IsDefaultName(Attr(g, "groupName")));

        XElement g;
        if (template != null)
        {
            g = new XElement(template);
            g.SetAttributeValue("groupName", group);
            if (g.Attribute("voice") != null || voice != null) g.SetAttributeValue("voice", voice ?? "");
        }
        else
        {
            g = new XElement("controlGroup",
                new XAttribute("groupName", group),
                new XAttribute("voice", voice ?? ""),
                new XAttribute("numPlayers", "2"),
                new XAttribute("alternating", "0"));
        }

        AppendIndented(emulator, g);
        return g;
    }

    XElement PlayerFor(XElement group, string control)
    {
        var m = PlayerPrefix.Match(control);
        var number = m.Success ? m.Groups[1].Value : "0";
        var player = group.Elements("player").FirstOrDefault(p => Attr(p, "number") == number);
        if (player != null) return player;

        player = new XElement("player", new XAttribute("number", number));
        var after = group.Elements("player")
            .Where(p => int.TryParse(Attr(p, "number"), out var n) && int.TryParse(number, out var want) && n < want)
            .LastOrDefault();
        if (after != null)
        {
            after.AddAfterSelf(player);
            player.AddBeforeSelf(new XText(IndentBefore(after)));
        }
        else
        {
            var first = group.Elements("player").FirstOrDefault();
            if (first != null)
            {
                first.AddBeforeSelf(player);
                first.AddBeforeSelf(new XText(IndentBefore(first)));
            }
            else AppendIndented(group, player);
        }
        return player;
    }

    /// <summary>
    /// A new control needs input codes or LEDBlinky won't know which LED it is. Borrow them from the same control
    /// elsewhere in this emulator, then from LEDBlinky's control defaults. Never from another emulator: its buttons
    /// may be wired differently. MAME doesn't need them (LEDBlinky reads MAME's own settings).
    /// </summary>
    string FindInputCodes(XElement emulator, string control)
    {
        string? Look(IEnumerable<XElement> pool) => pool
            .Where(c => Same(Attr(c, "name"), control))
            .Select(c => Attr(c, "inputCodes"))
            .FirstOrDefault(s => s.Length > 0);

        return Look(emulator.Descendants("control"))
               ?? Look(Root.Elements("controlDefaults").Where(d => Same(Attr(d, "groupName"), Attr(emulator, "emuname")))
                       .SelectMany(d => d.Descendants()))
               ?? "";
    }

    static void RemoveEmptyPlayers(XElement group)
    {
        foreach (var p in group.Elements("player").Where(p => !p.Elements().Any()).ToList()) RemoveWithIndent(p);
    }

    // ------------------------------------------------------------------ keeping the file tidy

    static string IndentBefore(XElement e) => e.PreviousNode is XText t && string.IsNullOrWhiteSpace(t.Value)
        ? t.Value
        : "\r\n" + new string(' ', 2 * e.Ancestors().Count());

    static void AppendIndented(XElement parent, XElement child)
    {
        int depth = parent.Ancestors().Count() + 1;
        string childIndent = "\r\n" + new string(' ', 2 * depth);
        string closeIndent = "\r\n" + new string(' ', 2 * (depth - 1));

        if (parent.LastNode is XText last && string.IsNullOrWhiteSpace(last.Value))
        {
            last.AddBeforeSelf(new XText(childIndent), child);
        }
        else
        {
            parent.Add(new XText(childIndent), child, new XText(closeIndent));
        }

        IndentChildren(child, depth);
    }

    /// <summary>Indents an element built in code, leaving copied elements alone.</summary>
    static void IndentChildren(XElement e, int depth)
    {
        if (!e.Elements().Any() || e.Nodes().OfType<XText>().Any()) return;
        foreach (var c in e.Elements().ToList())
        {
            c.AddBeforeSelf(new XText("\r\n" + new string(' ', 2 * (depth + 1))));
            IndentChildren(c, depth + 1);
        }
        e.Add(new XText("\r\n" + new string(' ', 2 * depth)));
    }

    static void RemoveWithIndent(XElement e)
    {
        if (e.PreviousNode is XText t && string.IsNullOrWhiteSpace(t.Value)) t.Remove();
        e.Remove();
    }

    // ------------------------------------------------------------------ saving

    public string ToXml()
    {
        var sb = new StringBuilder();
        if (_doc.Declaration != null) sb.Append(_doc.Declaration).Append("\r\n");
        var body = new StringBuilder();
        foreach (var node in _doc.Nodes()) body.Append(node.ToString(SaveOptions.DisableFormatting));
        sb.Append(body.ToString().TrimStart('\r', '\n'));
        if (!sb.ToString().EndsWith("\n")) sb.Append("\r\n");
        return sb.ToString();
    }

    /// <summary>
    /// Writes the file. The old one is copied to <paramref name="backupDir"/> first, the new text is checked by
    /// reading it back, and it is written to a temporary file that then replaces the real one, so a failure part
    /// way through can't leave LEDBlinky with half a file. Returns the backup's path, or null if there was nothing
    /// to back up.
    /// </summary>
    public string? Save(string path, string backupDir)
    {
        var text = ToXml();
        Parse(text); // throws if somehow not valid XML: never write a file LEDBlinky can't read

        string? backup = File.Exists(path) ? Backup.Make(path, backupDir) : null;

        var temp = path + ".saving";
        File.WriteAllText(temp, text, new UTF8Encoding(_hadBom));
        File.Move(temp, path, overwrite: true);
        return backup;
    }

    /// <summary>A starting file, for someone who has never saved anything in the LEDBlinky Controls Editor.</summary>
    public static ControlsFile NewEmpty() => Parse(
        "<?xml version=\"1.0\"?>\r\n<dat>\r\n  <meta>\r\n    <description>LEDBlinky Emulator and ROM Controls Data</description>\r\n  </meta>\r\n</dat>\r\n");
}
