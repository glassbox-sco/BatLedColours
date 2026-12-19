using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using BatLedColours.Core;

namespace BatLedColours.SelfTest;

public static class Program
{
    static int _passed;
    static int _failed;

    static void Check(bool condition, string name)
    {
        if (condition) { _passed++; Console.WriteLine("  ok    " + name); }
        else { _failed++; Console.WriteLine("  FAIL  " + name); }
    }

    // Shaped like a real LEDBlinkyControls.xml: meta, emulators with control groups, a front end, control defaults.
    const string Sample = @"<?xml version=""1.0""?>
<dat>
  <meta>
    <description>LEDBlinky Emulator and ROM Controls Data</description>
  </meta>
  <!-- keep this comment -->
  <emulator emuname=""MAME"" emuDesc="""">
    <controlGroup groupName=""sf2"" voice=""Street Fighter 2"" numPlayers=""2"" alternating=""0"">
      <player number=""1"">
        <control name=""P1_BUTTON1"" voice=""Jab"" color=""Red"" inputCodes=""""/>
        <control name=""P1_BUTTON2"" voice=""Strong"" color=""Blue"" inputCodes=""""/>
      </player>
    </controlGroup>
  </emulator>
  <emulator emuname=""snes"" emuDesc=""Super Nintendo"">
    <controlGroup groupName=""DEFAULT"" voice="""" numPlayers=""2"" alternating=""0"">
      <player number=""1"">
        <control name=""P1_BUTTON1"" voice=""B"" color=""Yellow"" inputCodes=""JOYCODE_1_BUTTON1""/>
        <control name=""P1_BUTTON2"" voice=""A"" color=""Red"" inputCodes=""JOYCODE_1_BUTTON2""/>
        <control name=""P1_START"" voice=""Start"" color=""White"" inputCodes=""JOYCODE_1_BUTTON9""/>
      </player>
      <player number=""2"">
        <control name=""P2_BUTTON1"" voice=""B"" color=""Yellow"" inputCodes=""JOYCODE_2_BUTTON1""/>
      </player>
    </controlGroup>
  </emulator>
  <frontEnd fename=""HyperSpin"">
    <control name=""SELECT"" voice=""Select""/>
  </frontEnd>
  <controlDefaults groupName=""MAME"">
    <control name=""P1_BUTTON3"" inputCodes=""KEYCODE_SPACE""/>
  </controlDefaults>
</dat>
";

    public static int Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "batledcolours-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Controls();
            Saving(root);
            Palette(root);
            Scanner(root);
            Names(root);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("  FAIL  unexpected exception: " + ex);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    static void Controls()
    {
        Console.WriteLine("Reading LEDBlinkyControls.xml");
        var f = ControlsFile.Parse(Sample);
        Check(f.EmulatorNames.SequenceEqual(new[] { "MAME", "snes" }), "finds both emulators");
        Check(f.HasGroup("mame", "SF2"), "group lookups ignore case");
        Check(f.DefaultGroupName("snes") == "DEFAULT", "finds the default group");
        Check(f.DefaultGroupName("MAME") == null, "MAME has no default group");
        var sf2 = f.GetColours("MAME", "sf2");
        Check(sf2["P1_BUTTON1"] == "Red" && sf2["P1_BUTTON2"] == "Blue", "reads a game's colours");
        var eff = f.GetEffectiveColours("snes", "smw", out var own);
        Check(!own && eff["P1_BUTTON1"] == "Yellow", "a game with no group falls back to the default");

        var all = f.AllGroups("snes");
        Check(all.Count == 1 && all["default"]["P1_START"] == "White", "reads all groups at once");

        var ini = ColorsIni.Parse("; colours\r\n[sf2]\r\nP1_BUTTON1=Red\r\nP1_BUTTON2 = Blue\r\n[1942]\r\nP1_START=White\r\n");
        Check(ini.Count == 2 && ini.For("SF2")!["P1_BUTTON2"] == "Blue" && ini.For("nope") == null, "reads Colors.ini");

        Console.WriteLine("Changing colours");
        f.SetColours("MAME", "sf2", new Dictionary<string, string?> { ["P1_BUTTON1"] = "Green", ["P1_BUTTON2"] = null });
        sf2 = f.GetColours("MAME", "sf2");
        Check(sf2["P1_BUTTON1"] == "Green", "changes an existing colour");
        Check(!sf2.ContainsKey("P1_BUTTON2"), "null removes the control (not used in this game)");

        f.SetColours("snes", "smw", new Dictionary<string, string?>
        {
            ["P1_BUTTON1"] = "Blue",
            ["P2_START"] = "Orange",
        }, voice: "Super Mario World");
        Check(f.HasGroup("snes", "smw"), "creates a group for a new game");
        var smw = f.GetColours("snes", "smw");
        Check(smw["P1_BUTTON1"] == "Blue" && smw["P1_BUTTON2"] == "Red", "new game starts as a copy of the default");
        Check(smw["P2_START"] == "Orange", "adds a control the default didn't have");
        var x = XDocument.Parse(f.ToXml());
        var smwEl = x.Root!.Elements("emulator").Single(e => (string?)e.Attribute("emuname") == "snes")
            .Elements("controlGroup").Single(g => (string?)g.Attribute("groupName") == "smw");
        Check((string?)smwEl.Attribute("voice") == "Super Mario World", "sets the spoken name");
        var b1 = smwEl.Descendants("control").Single(c => (string?)c.Attribute("name") == "P1_BUTTON1");
        Check((string?)b1.Attribute("inputCodes") == "JOYCODE_1_BUTTON1", "keeps the default's input codes");
        var p2start = smwEl.Descendants("control").Single(c => (string?)c.Attribute("name") == "P2_START");
        Check((string?)p2start.Parent!.Attribute("number") == "2", "puts a P2 control under player 2");
        Check(f.GetColours("snes", "DEFAULT")["P1_BUTTON1"] == "Yellow", "the default itself is untouched");

        f.SetColours("MAME", "dkong", new Dictionary<string, string?> { ["P1_BUTTON3"] = "Red" });
        var dkong = f.GetColours("MAME", "dkong");
        Check(dkong["P1_BUTTON3"] == "Red" && dkong.Count == 1, "new MAME game without a default starts empty, not as a copy of another game");
        Check(f.ToXml().Contains("name=\"P1_BUTTON3\" voice=\"\" color=\"Red\" inputCodes=\"KEYCODE_SPACE\""), "borrows input codes from the emulator's control defaults");
        Check(!f.NeedsDefaultLayout("MAME") && !f.NeedsDefaultLayout("snes") && f.NeedsDefaultLayout("n64"), "knows which emulators need a default layout");

        f.SetColours("n64", "mario64", new Dictionary<string, string?> { ["P1_BUTTON1"] = "Cyan" });
        Check(f.EmulatorNames.Contains("n64"), "adds an emulator that wasn't in the file");
        Check(f.ToXml().Contains("name=\"P1_BUTTON1\" voice=\"\" color=\"Cyan\" inputCodes=\"\""), "never borrows input codes from another emulator");
        Check(f.EmulatorNames.ToList().IndexOf("n64") == 2, "new emulator goes after the others, before front ends");

        Check(f.RemoveGroup("snes", "smw") && !f.HasGroup("snes", "smw"), "removing a game's colours");
        Check(!f.RemoveGroup("snes", "nothere"), "removing a game that has none is harmless");

        var text = f.ToXml();
        Check(text.Contains("<!-- keep this comment -->"), "keeps comments");
        Check(text.Contains("<frontEnd fename=\"HyperSpin\">") && text.Contains("controlDefaults"), "keeps front ends and defaults");
        Check(text.StartsWith("<?xml version=\"1.0\"?>\r\n<dat>"), "keeps the declaration, no blank line after it");
        Check(!text.Contains("\n\n\n"), "no runs of blank lines left behind");
        ControlsFile.Parse(text);
        Check(true, "result is valid XML");

        var empty = ControlsFile.NewEmpty();
        empty.SetColours("MAME", "pacman", new Dictionary<string, string?> { ["P1_START"] = "White" });
        Check(ControlsFile.Parse(empty.ToXml()).GetColours("MAME", "pacman")["P1_START"] == "White", "works from an empty file");
    }

    static void Saving(string root)
    {
        Console.WriteLine("Saving");
        var dir = Path.Combine(root, "LEDBlinky");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, ControlsFile.FileName);
        File.WriteAllText(path, Sample, new UTF8Encoding(true));
        var backups = Path.Combine(root, "backups");

        var f = ControlsFile.Load(path);
        f.SetColours("MAME", "sf2", new Dictionary<string, string?> { ["P1_BUTTON1"] = "Purple" });
        var backup = f.Save(path, backups);
        Check(backup != null && File.Exists(backup), "makes a backup");
        Check(File.ReadAllText(backup!).Contains("color=\"Red\""), "backup holds the old colours");
        Check(ControlsFile.Load(path).GetColours("MAME", "sf2")["P1_BUTTON1"] == "Purple", "saved file has the new colour");
        var bytes = File.ReadAllBytes(path);
        Check(bytes[0] == 0xEF && bytes[1] == 0xBB, "keeps the byte order mark the file had");
        Check(!File.Exists(path + ".saving"), "no temporary file left behind");

        for (int i = 0; i < Backup.Keep + 5; i++) Backup.Make(path, backups);
        Check(Directory.GetFiles(backups).Length == Backup.Keep, "keeps only the newest backups");
    }

    static void Palette(string root)
    {
        Console.WriteLine("Color-RGB.ini");
        var p = ColourPalette.Parse("; LEDBlinky colours\r\n[Colors]\r\nRed=48,0,0\r\nBlue = 0, 0, 48\r\nbroken=1,2\r\nRed=1,1,1\r\n");
        Check(p.Colours.Count == 2, "reads valid lines only, first one wins");
        Check(p.Find("blue")?.B == 48, "finds colours ignoring case");
        Check(p.Find("Red")!.ToScreen() == (255, 0, 0), "converts 0-48 to screen colours");
        Check(ColourPalette.Load(Path.Combine(root, "missing.ini")).Colours.Count >= 8, "falls back to built-in colours");
        Check(ColourPalette.ValidateNewName("Red", p) != null, "won't add a duplicate name");
        Check(ColourPalette.ValidateNewName("Bad Name", p) != null, "won't add a name with spaces");
        Check(ColourPalette.ValidateNewName("Teal2", p) == null, "accepts a good name");

        var file = Path.Combine(root, "Color-RGB.ini");
        File.WriteAllText(file, "Red=48,0,0");
        ColourPalette.AppendToFile(file, new LedColour("Teal", 0, 30, 60), Path.Combine(root, "backups"));
        var again = ColourPalette.Load(file);
        Check(again.Find("Teal") is { R: 0, G: 30, B: 48 }, "adds a colour, clamped to 48");
        Check(again.Find("Red") != null, "keeps the colours already there");
    }

    static void Scanner(string root)
    {
        Console.WriteLine("Finding games");
        var roms = Path.Combine(root, "RetroBat", "roms");
        Directory.CreateDirectory(Path.Combine(roms, "snes", "images"));
        Directory.CreateDirectory(Path.Combine(roms, "ps3", "Gran Turismo 5.ps3"));
        Directory.CreateDirectory(Path.Combine(roms, "empty"));
        File.WriteAllText(Path.Combine(roms, "snes", "smw.sfc"), "");
        File.WriteAllText(Path.Combine(roms, "snes", "zelda.zip"), "");
        File.WriteAllText(Path.Combine(roms, "snes", "readme.txt"), "");
        File.WriteAllText(Path.Combine(roms, "snes", "images", "smw.png"), "");
        File.WriteAllText(Path.Combine(roms, "snes", "gamelist.xml"),
            "<gameList><game><path>./smw.sfc</path><name>Super Mario World</name></game></gameList>");

        var names = new EmulatorNames();
        var systems = GameScanner.ListSystems(roms, names);
        Check(systems.Select(s => s.System).SequenceEqual(new[] { "ps3", "snes" }), "lists systems with games, skips empty ones");
        var snes = GameScanner.ListGames(systems.Single(s => s.System == "snes").Folder);
        Check(snes.Select(g => g.Rom).SequenceEqual(new[] { "smw", "zelda" }), "lists games, skips media and text files");
        Check(snes[0].DisplayName == "Super Mario World", "uses gamelist.xml names");
        var ps3 = GameScanner.ListGames(systems.Single(s => s.System == "ps3").Folder);
        Check(ps3.Single().Rom == "Gran Turismo 5", "a game folder counts, named like the hook names it");
    }

    static void Names(string root)
    {
        Console.WriteLine("Emulator names");
        var def = new EmulatorNames();
        Check(def.For("fbneo") == "MAME FBNeo" && def.For("snes") == "snes", "same defaults as BatLedBlinky");
        Check(EmulatorNames.IsMameFamily("MAME CPS2") && !EmulatorNames.IsMameFamily("snes"), "spots MAME-family names");

        var rb = Path.Combine(root, "RB2");
        var cfg = EmulatorNames.HookConfigPath(rb);
        Directory.CreateDirectory(Path.GetDirectoryName(cfg)!);
        File.WriteAllText(cfg, "{ \"SystemToEmulator\": { \"snes\": \"SNES\" }, \"PassSystemAsEmulator\": false, \"FallbackEmulator\": \"OTHER\" }");
        var n = EmulatorNames.Load(rb);
        Check(n.Source == cfg, "reads BatLedBlinky's config when installed");
        Check(n.For("snes") == "SNES" && n.For("nes") == "OTHER", "follows its mapping and fallback");

        Check(Layout.Standard.Count == 16 && Layout.Standard[6] == "P1_START", "16 standard controls");
        Check(Layout.MirrorName("P1_BUTTON4", 2) == "P2_BUTTON4" && Layout.MirrorName("SELECT", 2) == null, "mirrors names between players");
    }
}
