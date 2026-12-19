using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BatLedColours.Core;

/// <summary>One button on the cabinet: its LEDBlinky control name, a short label, and the input codes LEDBlinky
/// uses to find its LED.</summary>
public sealed record CabControl(string Control, string Label, string Codes);

public sealed record CabPlayer(int Number, IReadOnlyList<CabControl> Buttons, CabControl? Start, CabControl? Coin)
{
    public IEnumerable<CabControl> All => Buttons.Concat(new[] { Start, Coin }.OfType<CabControl>());
}

/// <summary>
/// The user's own cabinet, read from LEDBlinkyInputMap.xml. LEDBlinky's configuration wizard writes that file
/// for every setup, so nothing about any one cabinet is built into the app: players, buttons and system buttons
/// all come from it. Without the file, a plain 2-player, 6-button panel is assumed.
/// </summary>
public sealed class Cabinet
{
    public const string FileName = "LEDBlinkyInputMap.xml";

    public List<CabPlayer> Players { get; } = new();
    public List<CabControl> SystemButtons { get; } = new();

    /// <summary>True when this came from the user's input map rather than the assumed panel.</summary>
    public bool FromWiring { get; private init; }

    public IEnumerable<CabControl> All => Players.SelectMany(p => p.All).Concat(SystemButtons);

    public IReadOnlyDictionary<string, string> Codes =>
        All.Where(c => c.Codes.Length > 0)
           .GroupBy(c => c.Control, StringComparer.OrdinalIgnoreCase)
           .ToDictionary(g => g.Key, g => g.First().Codes, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every control with its codes, empty ones included (an empty value means "not wired").</summary>
    public IReadOnlyDictionary<string, string> AllCodes =>
        All.GroupBy(c => c.Control, StringComparer.OrdinalIgnoreCase)
           .ToDictionary(g => g.Key, g => g.First().Codes, StringComparer.OrdinalIgnoreCase);

    public int ButtonCount => Players.Sum(p => p.Buttons.Count);

    /// <summary>Buttons with no input codes: on the panel, but LEDBlinky can't tell which LED they are.</summary>
    public IReadOnlyList<CabControl> Unwired => All.Where(c => c.Codes.Length == 0).ToList();

    /// <summary>Used when there is no input map: 2 players with 6 buttons, Start and Coin each.</summary>
    public static Cabinet Assumed()
    {
        var c = new Cabinet { FromWiring = false };
        for (int p = 1; p <= 2; p++)
        {
            var buttons = Enumerable.Range(1, 6)
                .Select(b => new CabControl(ControlNames.Button(p, b), "B" + b, InputCodes.Standard(ControlNames.Button(p, b))))
                .ToList();
            c.Players.Add(new CabPlayer(p, buttons,
                new CabControl(ControlNames.Start(p), "START", InputCodes.Standard(ControlNames.Start(p))),
                new CabControl(ControlNames.Coin(p), "COIN", InputCodes.Standard(ControlNames.Coin(p)))));
        }
        return c;
    }

    /// <summary>
    /// Reads the input map. Every labelled port counts; the red, green and blue ports of one RGB button share a
    /// label. Labels like P1B1, P2START and P1COIN become player buttons; any other labelled port (SELECT, EXIT,
    /// PAUSE...) becomes a menu button. A button whose ports have no input codes is still part of the panel, but
    /// LEDBlinky can't light it for a game until it gets some (<see cref="Unwired"/> lists them).
    /// <paramref name="names"/> is used to name menu buttons the way the user's controls file already does.
    /// </summary>
    public static Cabinet Load(string? path, ControlsFile? names = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return Assumed();
            return Parse(File.ReadAllText(path), names) ?? Assumed();
        }
        catch { return Assumed(); }
    }

    public static Cabinet? Parse(string xml, ControlsFile? names = null)
    {
        var doc = XDocument.Parse(xml);
        var seen = new Dictionary<string, (string Label, string Codes)>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var port in doc.Descendants().Where(e => e.Attribute("inputCodes") != null))
        {
            var label = ((string?)port.Attribute("label") ?? (string?)port.Attribute("name") ?? "").Trim();
            var codes = ((string?)port.Attribute("inputCodes") ?? "").Trim();
            if (label.Length == 0) continue; // an unused port
            if (seen.TryGetValue(label, out var had))
            {
                if (had.Codes.Length == 0 && codes.Length > 0) seen[label] = (label, codes);
                continue;
            }
            seen[label] = (label, codes);
            order.Add(label);
        }
        if (seen.Count == 0) return null;

        var cab = new Cabinet { FromWiring = true };
        var players = new SortedDictionary<int, (List<(int N, CabControl C)> Buttons, CabControl? Start, CabControl? Coin)>();
        (List<(int, CabControl)>, CabControl?, CabControl?) Slot(int p) =>
            players.TryGetValue(p, out var s) ? s : (new List<(int, CabControl)>(), null, null);

        foreach (var label in order)
        {
            var codes = seen[label].Codes;
            var parsed = ControlNames.FromLabel(label);
            if (parsed is { Kind: ControlKind.Button } b)
            {
                var s = Slot(b.Player);
                s.Item1.Add((b.Index, new CabControl(ControlNames.Button(b.Player, b.Index), "B" + b.Index, codes)));
                players[b.Player] = s;
            }
            else if (parsed is { Kind: ControlKind.Start } st)
            {
                var s = Slot(st.Player);
                players[st.Player] = (s.Item1, new CabControl(ControlNames.Start(st.Player), "START", codes), s.Item3);
            }
            else if (parsed is { Kind: ControlKind.Coin } co)
            {
                var s = Slot(co.Player);
                players[co.Player] = (s.Item1, s.Item2, new CabControl(ControlNames.Coin(co.Player), "COIN", codes));
            }
            else if (!IsAnalog(codes))
            {
                cab.SystemButtons.Add(new CabControl(SystemControlName(label, codes, names), Pretty(label), codes));
            }
        }

        foreach (var (number, s) in players)
        {
            // A "player" with no buttons is usually a Start or Coin port reused as a menu button (P3START, say):
            // show it in the menu strip rather than as an empty player.
            if (s.Buttons.Count == 0)
            {
                foreach (var extra in new[] { s.Start, s.Coin }.OfType<CabControl>())
                    cab.SystemButtons.Add(extra with { Label = $"P{number} {Pretty(extra.Label)}" });
                continue;
            }
            cab.Players.Add(new CabPlayer(number, s.Buttons.OrderBy(x => x.N).Select(x => x.C).ToList(), s.Start, s.Coin));
        }

        // Two ports for the same control (rare) would make two buttons with one name: keep the first.
        var dupes = cab.SystemButtons.GroupBy(c => c.Control, StringComparer.OrdinalIgnoreCase).SelectMany(g => g.Skip(1)).ToList();
        foreach (var d in dupes) cab.SystemButtons.Remove(d);

        return cab.Players.Count == 0 && cab.SystemButtons.Count == 0 ? null : cab;
    }

    /// <summary>
    /// The cabinet as the user described it. Input codes still come from the wiring where it has them (matched
    /// by control name, and menu buttons by label), then from MAME's standard keys. A menu button the wiring
    /// doesn't know gets no codes: it shows in the picture, but LEDBlinky can't light it for a game.
    /// </summary>
    public static Cabinet FromSpec(CabinetSpec spec, Cabinet? wiring)
    {
        spec = spec.Clamped();
        var codes = wiring?.Codes ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string CodesFor(string control) => codes.TryGetValue(control, out var v) ? v : InputCodes.Standard(control);

        var c = new Cabinet { FromWiring = false };
        for (int p = 1; p <= spec.Players; p++)
        {
            var ps = spec.PlayerList[p - 1];
            var buttons = Enumerable.Range(1, ps.Buttons)
                .Select(b => new CabControl(ControlNames.Button(p, b), "B" + b, CodesFor(ControlNames.Button(p, b))))
                .ToList();
            c.Players.Add(new CabPlayer(p, buttons,
                ps.Start ? new CabControl(ControlNames.Start(p), "START", CodesFor(ControlNames.Start(p))) : null,
                ps.Coin ? new CabControl(ControlNames.Coin(p), "COIN", CodesFor(ControlNames.Coin(p))) : null));
        }

        foreach (var name in spec.MenuButtons)
        {
            var known = wiring?.SystemButtons.FirstOrDefault(b =>
                string.Equals(b.Label, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(b.Control, name, StringComparison.OrdinalIgnoreCase));
            if (known != null) { c.SystemButtons.Add(known with { Label = name }); continue; }
            var clean = Regex.Replace(name.ToUpperInvariant(), "[^A-Z0-9]+", "_").Trim('_');
            var control = "UI_" + (clean.Length == 0 ? "BUTTON" : clean);
            if (c.SystemButtons.Any(b => string.Equals(b.Control, control, StringComparison.OrdinalIgnoreCase))) continue;
            c.SystemButtons.Add(new CabControl(control, name, ""));
        }
        return c;
    }

    /// <summary>Trackballs, spinners and the like have a word for a code, not a key. They aren't buttons.</summary>
    static bool IsAnalog(string codes) => codes.Length > 0 && !codes.Contains("CODE_", StringComparison.OrdinalIgnoreCase);

    static string Pretty(string label) =>
        label.Length <= 3 ? label.ToUpperInvariant() : char.ToUpperInvariant(label[0]) + label[1..].ToLowerInvariant();

    /// <summary>
    /// Picks a control name for a system button: the name the user's controls file already gives a control with
    /// the same key (so it matches what they set up before), then MAME's own name for that key, then one made
    /// from the label.
    /// </summary>
    static string SystemControlName(string label, string codes, ControlsFile? names)
    {
        var key = InputCodes.FirstKey(codes);
        if (key == null) return "UI_" + Regex.Replace(label.ToUpperInvariant(), "[^A-Z0-9]+", "_").Trim('_');
        if (names != null)
        {
            var found = names.NameForCode(key);
            if (found != null) return found;
        }
        var clean = Regex.Replace(label.ToUpperInvariant(), "[^A-Z0-9]+", "_").Trim('_');
        return "UI_" + (clean.Length == 0 ? "BUTTON" : clean);
    }
}

/// <summary>
/// What the user says their cabinet has, on the Setup tab. In automatic mode the app reads LEDBlinky's input map
/// instead; this is for cabinets without one, or when the map isn't how the user wants the picture drawn.
/// </summary>
public sealed class CabinetSpec
{
    public bool Manual { get; set; }
    public int Players { get; set; } = 2;

    /// <summary>Always four entries, one per possible player; only the first <see cref="Players"/> are used.</summary>
    public List<PlayerSpec> PlayerList { get; set; } = DefaultPlayers();

    public List<string> MenuButtons { get; set; } = new();

    public const int MaxPlayers = 4;
    public const int MaxButtons = 12;
    public const int MaxMenuButtons = 12;

    static List<PlayerSpec> DefaultPlayers() => Enumerable.Range(0, MaxPlayers).Select(_ => new PlayerSpec()).ToList();

    public CabinetSpec Clamped()
    {
        var players = (PlayerList ?? new List<PlayerSpec>()).Take(MaxPlayers)
            .Select(p => new PlayerSpec { Buttons = Math.Clamp(p.Buttons, 1, MaxButtons), Start = p.Start, Coin = p.Coin })
            .ToList();
        while (players.Count < MaxPlayers) players.Add(new PlayerSpec());
        return new CabinetSpec
        {
            Manual = Manual,
            Players = Math.Clamp(Players, 1, MaxPlayers),
            PlayerList = players,
            MenuButtons = (MenuButtons ?? new List<string>()).Select(m => m.Trim()).Where(m => m.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxMenuButtons).ToList(),
        };
    }

    /// <summary>A starting point taken from a cabinet (usually the one read from the input map).</summary>
    public static CabinetSpec From(Cabinet c)
    {
        var spec = new CabinetSpec
        {
            Manual = false,
            Players = Math.Clamp(c.Players.Count == 0 ? 2 : c.Players.Max(p => p.Number), 1, MaxPlayers),
            MenuButtons = c.SystemButtons.Select(b => b.Label).ToList(),
        };
        foreach (var p in c.Players.Where(p => p.Number is >= 1 and <= MaxPlayers))
            spec.PlayerList[p.Number - 1] = new PlayerSpec
            {
                Buttons = Math.Clamp(p.Buttons.Count, 1, MaxButtons),
                Start = p.Start != null,
                Coin = p.Coin != null,
            };
        return spec;
    }
}

public sealed class PlayerSpec
{
    public int Buttons { get; set; } = 6;
    public bool Start { get; set; } = true;
    public bool Coin { get; set; } = true;
}

public enum ControlKind { Button, Start, Coin }

public sealed record ParsedLabel(ControlKind Kind, int Player, int Index);

/// <summary>LEDBlinky's names for player controls, and the other names the same controls go by.</summary>
public static class ControlNames
{
    public static string Button(int player, int index) => $"P{player}_BUTTON{index}";
    public static string Start(int player) => "START" + player;
    public static string Coin(int player) => "COIN" + player;

    static readonly Regex ButtonForm = new(@"^P(\d)[\s_\-]*(?:B|BTN|BUTTON|SW)[\s_\-]*(\d{1,2})$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex StartForm = new(@"^(?:P(\d)[\s_\-]*START|START[\s_\-]*(\d))$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex CoinForm = new(@"^(?:P(\d)[\s_\-]*COIN|COIN[\s_\-]*(\d))$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Reads P1B1, P1_BUTTON1, P1 Button 1, P1START, START1, P1COIN, COIN1 and similar.</summary>
    public static ParsedLabel? FromLabel(string? label)
    {
        var t = (label ?? "").Trim();
        if (t.Length == 0) return null;
        var m = ButtonForm.Match(t);
        if (m.Success) return new ParsedLabel(ControlKind.Button, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
        m = StartForm.Match(t);
        if (m.Success) return new ParsedLabel(ControlKind.Start, int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value), 0);
        m = CoinForm.Match(t);
        if (m.Success) return new ParsedLabel(ControlKind.Coin, int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value), 0);
        return null;
    }

    /// <summary>
    /// The name LEDBlinky uses in its controls file: P1_START becomes START1 and P1_COIN becomes COIN1 (Colors.ini
    /// and some older files use the P1_ form). Everything else is returned as it is.
    /// </summary>
    public static string Canonical(string control)
    {
        var p = FromLabel(control);
        return p?.Kind switch
        {
            ControlKind.Start => Start(p.Player),
            ControlKind.Coin => Coin(p.Player),
            ControlKind.Button when control.Contains('_') => Button(p.Player, p.Index),
            _ => control
        };
    }

    public static int? PlayerOf(string control) => FromLabel(control)?.Player;

    /// <summary>The same control for another player, or null if it isn't a player control.</summary>
    public static string? ForPlayer(string control, int player)
    {
        var p = FromLabel(control);
        return p?.Kind switch
        {
            ControlKind.Button => Button(player, p.Index),
            ControlKind.Start => Start(player),
            ControlKind.Coin => Coin(player),
            _ => null
        };
    }
}

public static class InputCodes
{
    /// <summary>
    /// MAME's standard keyboard codes, which an I-PAC sends out of the box. Only a last resort, for a cabinet
    /// with no input map. Player 2 buttons 5 and 6 are left out: setups differ, and a guess could light the
    /// wrong LED.
    /// </summary>
    static readonly IReadOnlyDictionary<string, string> MameKeyboardDefaults =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["P1_BUTTON1"] = "KEYCODE_LCONTROL",
            ["P1_BUTTON2"] = "KEYCODE_LALT",
            ["P1_BUTTON3"] = "KEYCODE_SPACE",
            ["P1_BUTTON4"] = "KEYCODE_LSHIFT",
            ["P1_BUTTON5"] = "KEYCODE_Z",
            ["P1_BUTTON6"] = "KEYCODE_X",
            ["START1"] = "KEYCODE_1",
            ["COIN1"] = "KEYCODE_5",
            ["P2_BUTTON1"] = "KEYCODE_A",
            ["P2_BUTTON2"] = "KEYCODE_S",
            ["P2_BUTTON3"] = "KEYCODE_Q",
            ["P2_BUTTON4"] = "KEYCODE_W",
            ["START2"] = "KEYCODE_2",
            ["COIN2"] = "KEYCODE_6",
        };

    public static string Standard(string control) =>
        MameKeyboardDefaults.TryGetValue(ControlNames.Canonical(control), out var v) ? v : "";

    /// <summary>The first keyboard code in a list like "|KEYCODE_LCONTROL|JOYCODE_1_BUTTON1".</summary>
    public static string? FirstKey(string? codes) =>
        (codes ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(c => c.StartsWith("KEYCODE_", StringComparison.OrdinalIgnoreCase));
}
