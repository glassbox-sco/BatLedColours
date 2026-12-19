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

    /// <summary>LEDBlinky's emulator whose default layout applies to every emulator without its own.</summary>
    public const string AllEmulators = "OTHER";

    readonly XDocument _doc;
    readonly bool _hadBom;

    /// <summary>Input codes from the user's LEDBlinkyInputMap.xml (their real wiring), if the app found it.</summary>
    public IReadOnlyDictionary<string, string> WiringCodes { get; set; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True when <see cref="WiringCodes"/> came from the user's input map. Then a control it lists with no codes
    /// really has none, and no codes are borrowed for it from anywhere else: they wouldn't match any LED.
    /// </summary>
    public bool WiringIsAuthoritative { get; set; }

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

    /// <summary>Same control, allowing for the two spellings of Start and Coin (START1 and P1_START).</summary>
    static bool SameControl(string a, string b) => Same(ControlNames.Canonical(a.Trim()), ControlNames.Canonical(b.Trim()));

    /// <summary>MAME itself, or an emulator LEDBlinky has been told to treat as MAME.</summary>
    static bool IsMameEmulator(XElement emulator) =>
        IsMameName(Attr(emulator, "emuname")) || Attr(emulator, "emulatorIsMAME") == "1";

    public bool IsMame(string emu)
    {
        var e = FindEmulator(emu);
        return e != null ? IsMameEmulator(e) : IsMameName(emu);
    }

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
    public bool NeedsDefaultLayout(string emu) => !IsMame(emu) && DefaultGroupName(emu) == null;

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
            var name = ControlNames.Canonical(Attr(c, "name"));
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
                var cn = ControlNames.Canonical(Attr(c, "name"));
                if (cn.Length > 0) colours.TryAdd(cn, Attr(c, "color"));
            }
            result[name] = colours;
        }
        return result;
    }

    /// <summary>
    /// The colours LEDBlinky will use for a game: the game's own group if it has one, otherwise the emulator's
    /// default group, otherwise (not for MAME) the all-emulators default under OTHER. <paramref name="isOwn"/> says
    /// whether the game has its own.
    /// </summary>
    public Dictionary<string, string> GetEffectiveColours(string emu, string game, out bool isOwn)
    {
        isOwn = HasGroup(emu, game);
        if (isOwn) return GetColours(emu, game);
        var def = DefaultGroupName(emu);
        if (def != null) return GetColours(emu, def);
        var other = AllEmulatorsDefault();
        return other != null && !IsMame(emu)
            ? GetColours(AllEmulators, other)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The default group of OTHER, which LEDBlinky uses for any emulator without its own default.</summary>
    public string? AllEmulatorsDefault() => DefaultGroupName(AllEmulators);

    /// <summary>
    /// The name the file already gives a non-player control with this keyboard code: first in the user's own games
    /// (UI_END for KEYCODE_ESC, say), then in LEDBlinky's MAME control defaults. Null if none.
    /// </summary>
    public string? NameForCode(string keyCode)
    {
        bool NotPlayer(string n) => ControlNames.FromLabel(n) == null && !n.StartsWith("CONTROL_", StringComparison.OrdinalIgnoreCase);
        bool Starts(XElement c) => Same(InputCodes.FirstKey(Attr(c, "inputCodes")) ?? "", keyCode);

        var inGames = EmulatorElements.SelectMany(e => e.Descendants("control"))
            .Where(c => NotPlayer(Attr(c, "name")) && Starts(c))
            .GroupBy(c => Attr(c, "name"), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();
        if (inGames != null) return inGames;

        return Root.Elements("controlDefaults").Where(d => IsMameName(Attr(d, "groupName")))
            .SelectMany(d => d.Elements("control"))
            .Where(c => Attr(c, "name").StartsWith("UI_", StringComparison.OrdinalIgnoreCase) && Starts(c))
            .Select(c => Attr(c, "name"))
            .FirstOrDefault();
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
        var touched = new HashSet<XElement>();

        foreach (var (rawControl, colour) in colours)
        {
            if (string.IsNullOrWhiteSpace(rawControl)) continue;
            var control = ControlNames.Canonical(rawControl.Trim());
            var existing = g.Descendants("control").Where(c => SameControl(Attr(c, "name"), control)).ToList();

            if (colour == null)
            {
                foreach (var c in existing)
                {
                    if (c.Parent != null) touched.Add(c.Parent);
                    RemoveWithIndent(c);
                }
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

        // Tidy away only the player sections this change emptied; LEDBlinky's own empty ones stay.
        foreach (var p in touched.Where(p => p.Parent != null && !p.Elements().Any())) RemoveWithIndent(p);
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
        // The same attributes LEDBlinky's Controls Editor writes for a new emulator.
        var el = new XElement("emulator",
            new XAttribute("romDefaultNameVoice", "0"),
            new XAttribute("ignoreGameQuitCommand", "0"),
            new XAttribute("emulatorIsMAME", IsMameName(emu) ? "1" : "0"),
            new XAttribute("emuname", emu),
            new XAttribute("emuDesc", ""));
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
                new XAttribute("alternating", "0"),
                new XAttribute("jukebox", "0"));

            // A new default borrows the lighting settings (active and inactive brightness) of the all-emulators
            // default, as LEDBlinky's own defaults carry them.
            if (IsDefaultName(group))
            {
                var other = FindEmulator(AllEmulators);
                var od = other == null ? null : other.Elements("controlGroup").FirstOrDefault(x => IsDefaultName(Attr(x, "groupName")));
                foreach (var name in new[] { "defaultActive", "defaultInactive" })
                {
                    var v = od == null ? null : (string?)od.Attribute(name);
                    if (v != null) g.SetAttributeValue(name, v);
                }
            }
        }

        AppendIndented(emulator, g);
        return g;
    }

    XElement PlayerFor(XElement group, string control)
    {
        var number = (ControlNames.PlayerOf(control) ?? 0).ToString();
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
    /// A new control needs input codes or LEDBlinky won't know which LED it is. MAME doesn't (LEDBlinky reads
    /// MAME's own settings), so MAME controls get none. For anything else, in order: the same control elsewhere in
    /// this emulator; the user's wiring (LEDBlinkyInputMap.xml); LEDBlinky's MAME control defaults, which describe
    /// the same physical buttons; and last, MAME's standard keyboard codes, which an I-PAC sends out of the box.
    /// Never from another emulator's games: that emulator may have been set up differently.
    /// </summary>
    string FindInputCodes(XElement emulator, string control) => ResolveInputCodes(emulator, control, out _);

    string ResolveInputCodes(XElement emulator, string control, out string source)
    {
        source = "";
        if (IsMameEmulator(emulator)) return "";

        control = ControlNames.Canonical(control);
        string? Look(IEnumerable<XElement> pool) => pool
            .Where(c => SameControl(Attr(c, "name"), control))
            .Select(c => Attr(c, "inputCodes"))
            .FirstOrDefault(s => s.Length > 0);

        var own = Look(emulator.Descendants("control"));
        if (own != null) { source = "this emulator"; return own; }

        if (WiringCodes.TryGetValue(control, out var wired))
        {
            if (wired.Length > 0) { source = "your wiring"; return wired; }
            if (WiringIsAuthoritative) return "";
        }

        var defaults = Root.Elements("controlDefaults").OrderByDescending(d => IsMameName(Attr(d, "groupName")))
            .SelectMany(d => d.Descendants());
        var def = Look(defaults);
        if (def != null) { source = "LEDBlinky's MAME defaults"; return def; }

        var std = InputCodes.Standard(control);
        if (std.Length > 0) { source = "standard I-PAC keys"; return std; }
        return "";
    }

    static bool IsMameName(string name) => name.Trim().Equals("MAME", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Makes a default layout for an emulator that has none, so the user never needs LEDBlinky's Controls Editor:
    /// every listed control with its colour and the input codes that tell LEDBlinky which LED it is.
    /// Returns, for each control, where its input codes came from ("" when none could be found).
    /// </summary>
    public Dictionary<string, string> CreateDefaultLayout(string emu, IReadOnlyDictionary<string, string> colours)
    {
        var existing = DefaultGroupName(emu);
        if (existing != null) throw new InvalidOperationException($"\"{emu}\" already has a default layout ({existing}).");

        var emulator = FindEmulator(emu) ?? AddEmulator(emu.Trim());
        var g = AddGroup(emulator, NewDefaultGroupName, "");
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rawControl, colour) in colours)
        {
            var control = ControlNames.Canonical(rawControl);
            var codes = ResolveInputCodes(emulator, control, out var source);
            sources[control] = codes.Length > 0 ? source : "";
            var el = new XElement("control",
                new XAttribute("name", control),
                new XAttribute("voice", ""),
                new XAttribute("color", colour),
                new XAttribute("inputCodes", codes));
            AppendIndented(PlayerFor(g, control), el);
        }
        return sources;
    }

    /// <summary>Which of these controls would get no input codes in a new default for this emulator.</summary>
    public IReadOnlyList<string> ControlsWithoutCodes(string emu, IEnumerable<string> controls)
    {
        var emulator = FindEmulator(emu) ?? new XElement("emulator", new XAttribute("emuname", emu));
        if (IsMameEmulator(emulator)) return Array.Empty<string>();
        return controls.Where(c => ResolveInputCodes(emulator, c, out _).Length == 0).ToList();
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
        // .NET writes empty elements as <x a="1" />; LEDBlinky writes <x a="1"/>. Match it so a save only changes
        // the lines that really changed.
        sb.Append(body.ToString().TrimStart('\r', '\n').Replace("\" />", "\"/>"));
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
