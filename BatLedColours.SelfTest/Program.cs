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
            Defaults(root);
            Saving(root);
            Palette(root);
            Scanner(root);
            Names(root);
            Wiring(root);
            Animations(root);
            Updates();
            RealFiles(root);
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
        Check(all.Count == 1 && all["default"]["START1"] == "White", "reads all groups at once, P1_START read as START1");

        var ini = ColorsIni.Parse("; colours\r\n[sf2]\r\nP1_BUTTON1=Red\r\nP1_BUTTON2 = Blue\r\n[1942]\r\nP1_START=White\r\n");
        Check(ini.Count == 2 && ini.For("SF2")!["P1_BUTTON2"] == "Blue" && ini.For("nope") == null && ini.For("1942")!["START1"] == "White", "reads Colors.ini");

        Console.WriteLine("Changing colours");
        f.SetColours("MAME", "sf2", new Dictionary<string, string?> { ["P1_BUTTON1"] = "Green", ["P1_BUTTON2"] = null });
        sf2 = f.GetColours("MAME", "sf2");
        Check(sf2["P1_BUTTON1"] == "Green", "changes an existing colour");
        Check(!sf2.ContainsKey("P1_BUTTON2"), "null removes the control (not used in this game)");

        f.SetColours("snes", "smw", new Dictionary<string, string?>
        {
            ["P1_BUTTON1"] = "Blue",
            ["START2"] = "Orange",
        }, voice: "Super Mario World");
        Check(f.HasGroup("snes", "smw"), "creates a group for a new game");
        var smw = f.GetColours("snes", "smw");
        Check(smw["P1_BUTTON1"] == "Blue" && smw["P1_BUTTON2"] == "Red", "new game starts as a copy of the default");
        Check(smw["START2"] == "Orange", "adds a control the default didn't have");
        Check(smw["START1"] == "White", "keeps the default's start button");
        var x = XDocument.Parse(f.ToXml());
        var smwEl = x.Root!.Elements("emulator").Single(e => (string?)e.Attribute("emuname") == "snes")
            .Elements("controlGroup").Single(g => (string?)g.Attribute("groupName") == "smw");
        Check((string?)smwEl.Attribute("voice") == "Super Mario World", "sets the spoken name");
        var b1 = smwEl.Descendants("control").Single(c => (string?)c.Attribute("name") == "P1_BUTTON1");
        Check((string?)b1.Attribute("inputCodes") == "JOYCODE_1_BUTTON1", "keeps the default's input codes");
        var p2start = smwEl.Descendants("control").Single(c => (string?)c.Attribute("name") == "START2");
        Check((string?)p2start.Parent!.Attribute("number") == "2", "puts a P2 control under player 2");
        Check(f.GetColours("snes", "DEFAULT")["P1_BUTTON1"] == "Yellow", "the default itself is untouched");

        f.SetColours("MAME", "dkong", new Dictionary<string, string?> { ["P1_BUTTON3"] = "Red" });
        var dkong = f.GetColours("MAME", "dkong");
        Check(dkong["P1_BUTTON3"] == "Red" && dkong.Count == 1, "new MAME game without a default starts empty, not as a copy of another game");
        Check(f.ToXml().Contains("name=\"P1_BUTTON3\" voice=\"\" color=\"Red\" inputCodes=\"\""), "MAME controls get no input codes (LEDBlinky reads MAME's own)");
        Check(!f.NeedsDefaultLayout("MAME") && !f.NeedsDefaultLayout("snes") && f.NeedsDefaultLayout("n64"), "knows which emulators need a default layout");

        f.SetColours("n64", "mario64", new Dictionary<string, string?> { ["P1_BUTTON1"] = "Cyan" });
        Check(f.EmulatorNames.Contains("n64"), "adds an emulator that wasn't in the file");
        Check(!f.ToXml().Contains("color=\"Cyan\" inputCodes=\"JOYCODE_1_BUTTON1\""), "never borrows input codes from another emulator's games");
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
        Check(ControlsFile.Parse(empty.ToXml()).GetColours("MAME", "pacman")["START1"] == "White", "works from an empty file, saving START1");
        Check(empty.ToXml().Contains("<player number=\"1\">"), "START1 goes under player 1");
    }

    static void Defaults(string root)
    {
        Console.WriteLine("Making a default layout without the Controls Editor");
        Check(ControlNames.FromLabel("P1B1") is { Kind: ControlKind.Button, Player: 1, Index: 1 }, "reads button labels");
        Check(ControlNames.Canonical("P1_START") == "START1" && ControlNames.Canonical("P2COIN") == "COIN2", "start and coin become START1 and COIN2");
        Check(ControlNames.Canonical("UI_END") == "UI_END" && ControlNames.FromLabel("TRACKBALL") == null, "leaves other names alone");

        var map = Path.Combine(root, "LEDBlinkyInputMap.xml");
        File.WriteAllText(map, @"<?xml version=""1.0""?>
<dat><ledController type=""6"" id=""1"" name=""iPACUltimateIO"">
  <port number=""1"" label=""P1B1"" type=""R"" inputCodes=""KEYCODE_LCONTROL""/>
  <port number=""2"" label=""P1B1"" type=""G"" inputCodes=""KEYCODE_LCONTROL""/>
  <port number=""3"" label=""P1B2"" type=""R"" inputCodes=""KEYCODE_LALT""/>
  <port number=""4"" label=""P2B5"" type=""R"" inputCodes=""KEYCODE_I""/>
  <port number=""5"" label=""P2B6"" type=""R"" inputCodes=""KEYCODE_K""/>
  <port number=""6"" label=""P2START"" type=""R"" inputCodes=""KEYCODE_2""/>
  <port number=""7"" label=""P3B1"" type=""R"" inputCodes=""""/>
  <port number=""8"" label=""EXIT"" type=""R"" inputCodes=""KEYCODE_ESC""/>
  <port number=""9"" label=""TRACKBALL"" type=""R"" inputCodes=""TRACKBALL""/>
  <port number=""10"" label="""" type="""" inputCodes=""""/>
</ledController></dat>");
        var f = ControlsFile.Parse(Sample);
        var cab = Cabinet.Load(map, f);
        Check(cab.FromWiring && cab.Players.Select(p => p.Number).SequenceEqual(new[] { 1, 2, 3 }), "reads players from the input map, wired or not");
        Check(cab.Unwired.Select(c => c.Control).SequenceEqual(new[] { "P3_BUTTON1" }), "knows which buttons have no input codes");
        Check(cab.Players[0].Buttons.Count == 2 && cab.Players[1].Buttons.Select(b => b.Control).SequenceEqual(new[] { "P2_BUTTON5", "P2_BUTTON6" }), "reads each player's buttons");
        Check(cab.Players[1].Start?.Control == "START2" && cab.Players[0].Start == null, "reads start buttons");
        Check(cab.SystemButtons.Count == 1 && cab.SystemButtons[0].Label == "Exit" && cab.SystemButtons[0].Codes == "KEYCODE_ESC", "menu buttons, not the trackball");
        Check(Cabinet.Load(Path.Combine(root, "nope.xml")).Players.Count == 2 && !Cabinet.Load(null).FromWiring, "no input map: 2 players with 6 buttons");

        var spec = new CabinetSpec { Manual = true, Players = 4, MenuButtons = { "Exit", "Pause", " " } };
        foreach (var ps in spec.PlayerList) ps.Buttons = 8;
        spec.PlayerList[3] = new PlayerSpec { Buttons = 4, Start = true, Coin = false };
        var manual = Cabinet.FromSpec(spec, cab);
        Check(manual.Players.Count == 4 && manual.Players.Take(3).All(p => p.Buttons.Count == 8 && p.Start != null && p.Coin != null), "a 4-player, 8-button cabinet by hand");
        Check(manual.Players[3].Buttons.Count == 4 && manual.Players[3].Start != null && manual.Players[3].Coin == null, "each player can differ");
        Check(manual.Codes["P2_BUTTON5"] == "KEYCODE_I" && !manual.Codes.ContainsKey("P1_BUTTON3"), "by hand still uses the wiring, and guesses nothing");
        Check(!manual.Codes.ContainsKey("P3_BUTTON2"), "no made-up codes for player 3");
        Check(manual.SystemButtons.Select(b => b.Label).SequenceEqual(new[] { "Exit", "Pause" }) && manual.SystemButtons[0].Codes == "KEYCODE_ESC", "menu buttons by name, matched to the wiring");
        var back = CabinetSpec.From(cab);
        Check(back.Players == 3 && back.PlayerList[0].Buttons == 2 && back.PlayerList[2].Buttons == 1 && !back.PlayerList[2].Start
              && back.MenuButtons.SequenceEqual(new[] { "Exit" }), "the Setup form starts from the wiring");

        var standard = Cabinet.Assumed().All.Select(c => c.Control).ToList();
        Check(Cabinet.Assumed().All.All(c => c.Codes.Length == 0), "the assumed panel has no made-up codes");
        Check(f.ControlsWithoutCodes("nes", standard).Count == standard.Count, "without the wiring, nothing is guessed");
        Check(f.ControlsWithoutCodes("snes", new[] { "P1_BUTTON1" }).Count == 0, "an emulator's own codes are reused");
        f.WiringCodes = cab.Codes;
        Check(f.ControlsWithoutCodes("nes", standard).SequenceEqual(standard.Except(cab.Codes.Keys)), "with the wiring, exactly the wired buttons are known");
        var g = ControlsFile.Parse(Sample);
        g.WiringCodes = cab.AllCodes;
        g.WiringIsAuthoritative = true;
        Check(g.ControlsWithoutCodes("nes", new[] { "P3_BUTTON1", "P1_BUTTON1" }).SequenceEqual(new[] { "P3_BUTTON1" }),
            "a button the wiring lists without codes gets none borrowed");

        var colours = standard.ToDictionary(c => c, c => "White");
        var sources = f.CreateDefaultLayout("nes", colours);
        Check(f.DefaultGroupName("nes") == "DEFAULT" && !f.NeedsDefaultLayout("nes"), "creates the default");
        Check(sources["P1_BUTTON1"] == "your wiring" && sources["P1_BUTTON3"] == "" && sources["START1"] == "", "says where codes came from, or that there were none");
        var x = XDocument.Parse(f.ToXml()).Root!.Elements("emulator").Single(e => (string?)e.Attribute("emuname") == "nes");
        string Code(string c) => (string)x.Descendants("control").Single(e => (string?)e.Attribute("name") == c).Attribute("inputCodes")!;
        Check(Code("P1_BUTTON1") == "KEYCODE_LCONTROL" && Code("P2_BUTTON6") == "KEYCODE_K", "uses the wiring's codes");
        Check(Code("P1_BUTTON3") == "" && Code("START1") == "", "never borrows LEDBlinky's MAME defaults or standard keys");
        Check(x.Descendants("player").Select(p => (string?)p.Attribute("number")).SequenceEqual(new[] { "1", "2" }), "players 1 and 2 in order");
        Check(f.GetEffectiveColours("nes", "smb", out var own)["COIN2"] == "White" && !own, "games then use the new default");

        f.SetColours("nes", "smb", new Dictionary<string, string?> { ["P1_BUTTON1"] = "Red" });
        Check(XDocument.Parse(f.ToXml()).Descendants("controlGroup").Single(g => (string?)g.Attribute("groupName") == "smb")
            .Descendants("control").Count() == 16, "a game copies the whole default, codes and all");

        bool threw = false;
        try { f.CreateDefaultLayout("snes", colours); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "won't make a second default");

        var mame = ControlsFile.NewEmpty();
        mame.CreateDefaultLayout("MAME", new Dictionary<string, string> { ["P1_BUTTON1"] = "Red" });
        Check(mame.ToXml().Contains("inputCodes=\"\""), "a MAME default needs no codes");
    }

    static void Updates()
    {
        Console.WriteLine("Update check");
        Check(UpdateCheck.Parse("v0.2.0") == new Version(0, 2, 0) && UpdateCheck.Parse("1.3") == new Version(1, 3, 0), "reads release tags");
        Check(UpdateCheck.Parse("v1.0.0-beta") == new Version(1, 0, 0) && UpdateCheck.Parse("latest") == null, "ignores suffixes and junk");
        Check(UpdateCheck.IsNewer("v0.3.0", "0.2.0") && !UpdateCheck.IsNewer("v0.2.0", "0.2.0") && !UpdateCheck.IsNewer("0.1.9", "0.2.0"), "compares versions");
        Check(UpdateCheck.IsNewer("0.10.0", "0.9.0"), "compares numbers, not text");
        Check(UpdateCheck.Parse("v0.2.0Beta") == new Version(0, 2, 0) && UpdateCheck.IsNewer("v0.2.1Beta", "0.2.0") && !UpdateCheck.IsNewer("v0.2.0Beta", "0.2.0"),
            "reads tags like v0.2.0Beta");
        var info = UpdateCheck.FromJson("{\"tag_name\":\"v0.3.0\",\"html_url\":\"https://example.org/r\",\"body\":\"Notes\",\"draft\":false}");
        Check(info is { Version: "0.3.0", Url: "https://example.org/r", Notes: "Notes" }, "reads GitHub's release JSON");
        Check(UpdateCheck.FromJson("{\"tag_name\":\"v0.3.0\",\"draft\":true}") == null && UpdateCheck.FromJson("{\"name\":\"x\"}") == null, "ignores drafts and untagged releases");
    }

    static void Animations(string root)
    {
        Console.WriteLine("Settings.ini and animations");
        var ini = IniFile.Parse(";comment\r\n[GameOptions]\r\nGameStartLWAFile=a.lwax\r\nX=1\r\n\r\n[FEOptions]\r\nFE=bigbox\r\n");
        Check(ini.Get("gameoptions", "gamestartlwafile") == "a.lwax" && ini.Get("FEOptions", "Nope") == null, "reads values, ignoring case");
        Check(ini.Set("GameOptions", "GameStartLWAFile", "b.lwax") && !ini.Set("GameOptions", "GameStartLWAFile", "b.lwax"), "changes a value once");
        ini.Set("GameOptions", "GamePlayLWAFile", "c.lwax");
        ini.Set("New", "K", "v");
        Check(ini.ToText() == ";comment\r\n[GameOptions]\r\nGameStartLWAFile=b.lwax\r\nX=1\r\nGamePlayLWAFile=c.lwax\r\n\r\n[FEOptions]\r\nFE=bigbox\r\n\r\n[New]\r\nK=v\r\n",
            "adds keys at the end of their section and new sections at the end");

        var anim = LwaxAnimation.Parse(@"<LEDAnimation>
  <Frame Number=""1"" Duration=""100""><Intensity LedHwType=""6"" Id=""1"" Value=""48,0,24,10""/><State LedHwType=""6"" Id=""1"" Value=""1,1,1,0""/></Frame>
  <Frame Number=""2"" Duration=""200""><State LedHwType=""6"" Id=""1"" Value=""0,1,1,1""/></Frame>
</LEDAnimation>");
        var ports = new List<PortRow>
        {
            new() { ControllerId = "1", ControllerType = "6", Number = 1, Label = "P1B1", Type = "R" },
            new() { ControllerId = "1", ControllerType = "6", Number = 2, Label = "P1B1", Type = "G" },
            new() { ControllerId = "1", ControllerType = "6", Number = 3, Label = "P1B1", Type = "B" },
            new() { ControllerId = "1", ControllerType = "6", Number = 4, Label = "EXIT", Type = "" },
        };
        Check(anim.Frames.Count == 2 && anim.TotalMs == 300, "reads frames and timing");
        Check(anim.ButtonColours(0, ports)["P1B1"] == (48, 0, 24) && anim.ButtonColours(0, ports)["EXIT"] == (0, 0, 0), "frame 1 colours, off ports dark");
        Check(anim.ButtonColours(1, ports)["P1B1"] == (0, 0, 24) && anim.ButtonColours(1, ports)["EXIT"] == (10, 10, 10), "frame 2 keeps frame 1's brightness");
        Check(anim.Fits(ports) && !anim.Fits(ports.Select(p => new PortRow { ControllerId = "2", ControllerType = "6", Number = p.Number, Label = p.Label, Type = p.Type })), "knows which controllers it fits");

        var lb = Path.Combine(root, "LB");
        Directory.CreateDirectory(Path.Combine(lb, "lwa", "GameSpecific", "GameStart"));
        File.WriteAllText(Path.Combine(lb, "lwa", "x.lwax"), "<LEDAnimation/>");
        File.WriteAllText(Path.Combine(lb, "lwa", "GameSpecific", "GameStart", "joust.lwax"), "<LEDAnimation/>");
        var files = AnimationFiles.List(lb);
        Check(files.Count == 1 && AnimationFiles.SettingValue(files[0]) == "x.lwax", "lists the lwa folder, not the per-game overrides; stores just the name");
        Check(AnimationFiles.Resolve(lb, "x.lwax") != null && AnimationFiles.Resolve(lb, "nope.lwax") == null && AnimationFiles.Resolve(lb, "") == null, "finds the file a setting names");

        var cmd = LedBlinkyCommands.SetButtons(new Dictionary<string, (int, int, int)> { ["P1B1"] = (48, 0, 24), ["EXIT"] = (10, 30, 0) }, ports);
        Check(cmd == "14 P1B1,R,48|P1B1,G,0|P1B1,B,24|EXIT,S,30", "builds LEDBlinky's set-ports command from the wiring");
        Check(LedBlinkyCommands.SetPorts(new[] { new PortRow { ControllerName = "iPACUltimateIO", ControllerId = "1", Number = 7 } }, 48) == "14 iPACUltimateIO,1,7,48", "lights a port by number");
        Check(LedBlinkyCommands.AllOff(ports) == "14 P1B1,R,0|P1B1,G,0|P1B1,B,0|EXIT,S,0", "all off");
        Check(LedBlinkyCommands.LightGame("sf2", "MAME") == "15 \"sf2\" \"MAME\"" && LedBlinkyCommands.PlayAnimation(Path.Combine("x", "lwa", "a b.lwax")) == "\"a b.lwax\"", "game and animation commands");
    }

    static void Wiring(string root)
    {
        Console.WriteLine("Wiring (LEDBlinkyInputMap.xml)");
        const string map = @"<?xml version=""1.0"" encoding=""UTF-8""?>
<dat>
  <meta>
    <description name=""Used by LEDBlinky for LED Input Map Data.""/>
  </meta>
  <ledController type=""6"" id=""1"" name=""iPACUltimateIO"">
    <port number=""1"" label=""P1B1"" type=""R"" inputCodes=""KEYCODE_LCONTROL""/>
    <port number=""2"" label=""P1B1"" type=""G"" inputCodes=""KEYCODE_LCONTROL""/>
    <port number=""3"" label=""P1B1"" type=""B"" inputCodes=""KEYCODE_LCONTROL""/>
    <port number=""4"" label=""P3B1"" type=""R"" inputCodes=""""/>
    <port number=""5"" label="""" type="""" inputCodes=""""/>
  </ledController>
</dat>
";
        var file = InputMapFile.Parse(map);
        var rows = file.Ports();
        Check(rows.Count == 5 && rows[0].ControllerName == "iPACUltimateIO" && rows[3].Label == "P3B1", "reads ports");
        Check(InputMapFile.Check(rows).Count == 0, "a good map has no problems");

        rows[3].InputCodes = "KEYCODE_RCONTROL";
        rows[4].Label = "P3B2"; rows[4].Type = "r"; rows[4].InputCodes = "KEYCODE_LCONTROL";
        var problems = InputMapFile.Check(rows);
        Check(problems.Count == 1 && problems[0].Contains("more than one button"), "spots one key on two buttons");
        rows[4].InputCodes = "KEYCODE_RSHIFT";
        Check(file.Apply(rows) == 4, "writes only what changed");
        var text = file.ToXml();
        Check(text.Contains(@"<port number=""4"" label=""P3B1"" type=""R"" inputCodes=""KEYCODE_RCONTROL""/>"), "keeps attribute order and style");
        Check(text.Contains(@"<port number=""5"" label=""P3B2"" type=""R"" inputCodes=""KEYCODE_RSHIFT""/>"), "names an unused port");
        var expect = map.Replace("\r\n", "\n");
        var got = text.Replace("\r\n", "\n").Replace("KEYCODE_RCONTROL", "").Replace(@"label=""P3B2"" type=""R"" inputCodes=""KEYCODE_RSHIFT""", @"label="""" type="""" inputCodes=""""");
        Check(got == expect, "nothing else in the file changes");

        Check(KeyNames.ToInputCode("A") == "KEYCODE_A" && KeyNames.ToInputCode("D5") == "KEYCODE_5", "letters and digits");
        Check(KeyNames.ToInputCode("LeftCtrl") == "KEYCODE_LCONTROL" && KeyNames.ToInputCode("Return") == "KEYCODE_ENTER", "modifiers and Enter");
        Check(KeyNames.ToInputCode("NumPad0") == "KEYCODE_0_PAD" && KeyNames.ToInputCode("F12") == "KEYCODE_F12", "numpad and F keys");
        Check(KeyNames.ToInputCode("VolumeUp") == null, "unknown keys give nothing");
    }

    /// <summary>
    /// Optional: set BATLED_REAL_FILES to a folder holding a real LEDBlinkyControls.xml and LEDBlinkyInputMap.xml
    /// to check them too. Nobody's own files are kept in the repository.
    /// </summary>
    static void RealFiles(string root)
    {
        var dir = Environment.GetEnvironmentVariable("BATLED_REAL_FILES");
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
        Console.WriteLine("Real files in " + dir);

        var src = Path.Combine(dir, ControlsFile.FileName);
        var f = ControlsFile.Load(src);
        var cab = Cabinet.Load(Path.Combine(dir, Cabinet.FileName), f);
        f.WiringCodes = cab.AllCodes;
        f.WiringIsAuthoritative = true;
        Console.WriteLine($"        cabinet: {string.Join(", ", cab.Players.Select(p => $"P{p.Number} {p.Buttons.Count} buttons" + (p.Start != null ? " +start" : "") + (p.Coin != null ? " +coin" : "")))}");
        Console.WriteLine($"        menu buttons: {string.Join(", ", cab.SystemButtons.Select(b => $"{b.Label}={b.Control} ({b.Codes})"))}");
        Console.WriteLine($"        emulators: {string.Join(", ", f.EmulatorNames)}");
        Check(cab.FromWiring && cab.Players.Count > 0, "reads the real input map");

        var all = cab.All.Where(c => c.Codes.Length > 0).Select(c => c.Control).ToList();
        Check(f.ControlsWithoutCodes("snes", all).Count == 0, "every wired real button has input codes for a new system");
        Check(f.ControlsWithoutCodes("snes", cab.Unwired.Select(c => c.Control)).Count == cab.Unwired.Count, "unwired real buttons get none");
        Console.WriteLine("        unwired: " + string.Join(", ", cab.Unwired.Select(c => c.Control)));

        var before = File.ReadAllText(src);
        var sources = f.CreateDefaultLayout("snes", all.ToDictionary(c => c, c => "White"));
        Console.WriteLine("        code sources: " + string.Join(", ", sources.GroupBy(kv => kv.Value).Select(g => $"{g.Key}: {g.Count()}")));
        f.SetColours("snes", "smw", new Dictionary<string, string?> { ["P1_BUTTON1"] = "Red" }, "Super Mario World");
        f.SetColours("teknoparrot", "vf2", new Dictionary<string, string?> { ["P1_BUTTON1"] = "Green", ["COIN1"] = null });
        var copy = Path.Combine(root, "real-" + ControlsFile.FileName);
        File.WriteAllText(copy, before);
        f.Save(copy, Path.Combine(root, "real-backups"));
        var again = ControlsFile.Load(copy);
        Check(again.GetColours("snes", "DEFAULT").Count == all.Count, "real file: new default saved");
        Check(again.GetColours("teknoparrot", "vf2")["P1_BUTTON1"] == "Green" && !again.GetColours("teknoparrot", "vf2").ContainsKey("COIN1"), "real file: existing game changed");
        Check(again.GetColours("MAME", "tron")["COIN1"] == "Red" && again.GetColours("OTHER", "DEFAULT").ContainsKey("CONTROL_JOY8WAY"), "real file: everything else intact");
        var text = File.ReadAllText(copy);
        Check(text.Contains("<baseInputCodes>") && text.Contains("fename=\"CoinOPS\""), "real file: front ends and codes intact");
        var diff = text.Split('\n').Length - before.Split('\n').Length;
        Console.WriteLine($"        file grew by {diff} lines");
        File.WriteAllText(Path.Combine(root, "..", "batledcolours-real-result.xml"), text);

        var settingsPath = Path.Combine(dir, LedBlinkySettings.FileName);
        if (File.Exists(settingsPath))
        {
            var ini = IniFile.Load(settingsPath);
            Check(ini.Get("GameOptions", "GameStartLWAFile") == "Pattern11.lwax" || ini.Get("GameOptions", "GameStartLWAFile") != null, "real Settings.ini: reads the game start animation");
            ini.Set("FEOptions", "FEScreenSaverLWAFile", "control_panel.lwax");
            var iniCopy = Path.Combine(root, "real-settings.ini");
            ini.Save(iniCopy, Path.Combine(root, "real-backups"));
            var a = File.ReadAllBytes(settingsPath);
            var b = File.ReadAllBytes(iniCopy);
            var expected = System.Text.Encoding.Latin1.GetBytes(System.Text.Encoding.Latin1.GetString(a)
                .Replace("\nFEScreenSaverLWAFile=\r\n", "\nFEScreenSaverLWAFile=control_panel.lwax\r\n"));
            Check(b.SequenceEqual(expected), "real Settings.ini: one value changed, every other byte kept (including its non-UTF-8 dash)");
        }
        var cp = Path.Combine(dir, "control_panel.lwax");
        if (File.Exists(cp))
        {
            var anim = LwaxAnimation.Load(cp);
            var portsForAnim = InputMapFile.Load(Path.Combine(dir, Cabinet.FileName)).Ports();
            var colours = anim.ButtonColours(0, portsForAnim);
            Console.WriteLine($"        control_panel.lwax: {anim.Frames.Count} frames, {anim.TotalMs} ms, controllers {string.Join(", ", anim.Controllers)}");
            Console.WriteLine("        frame 1: " + string.Join(", ", colours.Take(8).Select(kv => $"{kv.Key}={kv.Value}")));
            Check(anim.Fits(portsForAnim) && colours["P1B1"] == (0, 48, 48), "real animation: P1B1 is cyan in frame 1");
            var old = LwaxAnimation.Load(Path.Combine(dir, "3forsweep.lwax"));
            Check(!old.Fits(portsForAnim) && old.Frames.Count == 35, "real old LED-Wiz animation: read, but doesn't fit an I-PAC");
        }

        var mapPath = Path.Combine(dir, Cabinet.FileName);
        var im = InputMapFile.Load(mapPath);
        var ports = im.Ports();
        Console.WriteLine($"        input map: {ports.Count} ports, {ports.Select(p => p.Label).Where(l => l.Length > 0).Distinct().Count()} buttons, problems: {InputMapFile.Check(ports).Count}");
        foreach (var p in ports.Where(p => p.Label == "P3B1")) p.InputCodes = "KEYCODE_TEST";
        im.Apply(ports);
        var mapCopy = Path.Combine(root, "real-map.xml");
        im.Save(mapCopy, Path.Combine(root, "real-backups"));
        var beforeMap = File.ReadAllText(mapPath).Split('\n');
        var afterMap = File.ReadAllText(mapCopy).Split('\n');
        int changedLines = beforeMap.Zip(afterMap, (a, b) => a.TrimEnd('\r') == b.TrimEnd('\r') ? 0 : 1).Sum();
        Check(beforeMap.Length == afterMap.Length && changedLines == 3, "real input map: only P3B1's three ports changed");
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

        Check(Cabinet.Assumed().All.Count() == 16, "the assumed panel has 16 controls");
        Check(ControlNames.ForPlayer("P1_BUTTON4", 2) == "P2_BUTTON4" && ControlNames.ForPlayer("COIN1", 3) == "COIN3" && ControlNames.ForPlayer("UI_END", 2) == null, "copies names between players");
    }
}
