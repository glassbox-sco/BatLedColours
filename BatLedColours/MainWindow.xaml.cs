using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BatLedColours.Core;
using Microsoft.Win32;

namespace BatLedColours;

// ====================================================================== view models

public sealed class SystemItem
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string System { get; init; } = "";
    public string SentAs { get; init; } = "";
    public string TargetEmu { get; init; } = "";
    public string? Folder { get; init; }
}

public sealed class GameItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Rom { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public bool IsDefault { get; init; }
    public bool OnlyInLedBlinky { get; init; }

    public bool HasOwn { get; private set; }
    public string Title => IsDefault ? "\u2605  Default for all games" : DisplayName;
    public string Subtitle { get; private set; } = "";
    public Brush TitleBrush => IsDefault ? MainWindow.AccentBrush : MainWindow.TextBrush;
    public Brush[] Preview { get; private set; } = Array.Empty<Brush>();

    public void Update(bool hasOwn, string source, Brush[] preview)
    {
        HasOwn = hasOwn;
        Preview = preview;
        if (IsDefault) Subtitle = "Used by every game without its own colours";
        else
        {
            var rom = string.Equals(Rom, DisplayName, StringComparison.OrdinalIgnoreCase) ? "" : Rom + "  \u00b7  ";
            Subtitle = rom + source + (OnlyInLedBlinky ? "  \u00b7  not in your roms folder" : "");
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Preview)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Subtitle)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasOwn)));
    }
}

public sealed class CabButtonVm
{
    public string Control { get; init; } = "";
    public string Label { get; init; } = "";
    public double Size { get; init; } = 58;
    public Brush Face { get; init; } = Brushes.Black;
    public Brush Glow { get; init; } = Brushes.Transparent;
    public double GlowOpacity { get; init; }
    public Brush Ring { get; init; } = Brushes.Transparent;
    public DoubleCollection? Dash { get; init; }
    public double ShineOpacity { get; init; }
    public string ColourName { get; init; } = "";
    public string Tip { get; init; } = "";

    /// <summary>Hidden for the gap that keeps a short row of buttons lined up.</summary>
    public Visibility Shown { get; init; } = Visibility.Visible;
}

public sealed class PlayerVm
{
    public string Title { get; init; } = "";
    public IReadOnlyList<CabButtonVm> StartCoin { get; init; } = Array.Empty<CabButtonVm>();
    public IReadOnlyList<CabButtonVm> Buttons { get; init; } = Array.Empty<CabButtonVm>();
    public int Columns { get; init; } = 3;
}

/// <summary>One row of the Wiring tab: an LED port.</summary>
public sealed class PortVm : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<PortVm, string>? Edited;

    public PortRow Row { get; }
    public PortVm(PortRow row) => Row = row;

    public string Controller => Row.ControllerName.Length > 0 ? Row.ControllerName : "Controller " + Row.ControllerId;
    public int Number => Row.Number;

    public string Label
    {
        get => Row.Label;
        set => Change(value, v => Row.Label = v, Row.Label, nameof(Label), upper: true);
    }

    public string Type
    {
        get => Row.Type;
        set => Change(value, v => Row.Type = v, Row.Type, nameof(Type), upper: true);
    }

    public string InputCodes
    {
        get => Row.InputCodes;
        set => Change(value, v => Row.InputCodes = v, Row.InputCodes, nameof(InputCodes), upper: true);
    }

    string _captureText = "Press...";
    public string CaptureText
    {
        get => _captureText;
        set { _captureText = value; Raise(nameof(CaptureText)); }
    }

    public Brush Swatch => Row.Label.Length == 0 ? MainWindow.UnusedPortBrush : Row.Type.ToUpperInvariant() switch
    {
        "R" => Brushes.Red,
        "G" => Brushes.LimeGreen,
        "B" => Brushes.DodgerBlue,
        _ => Brushes.White,
    };

    /// <summary>Sets a value without telling anyone it was edited (used when one edit updates its sibling ports).</summary>
    public void SetQuietly(string? label = null, string? type = null, string? codes = null)
    {
        if (label != null) Row.Label = label;
        if (type != null) Row.Type = type;
        if (codes != null) Row.InputCodes = codes;
        Raise(nameof(Label)); Raise(nameof(Type)); Raise(nameof(InputCodes)); Raise(nameof(Swatch));
    }

    void Change(string? value, Action<string> set, string old, string name, bool upper)
    {
        var v = (value ?? "").Trim();
        if (upper) v = v.ToUpperInvariant();
        if (v == old) return;
        set(v);
        Raise(name);
        Raise(nameof(Swatch));
        Edited?.Invoke(this, name);
    }

    void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One LED in the animation preview.</summary>
public sealed class LedVm : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Label { get; init; } = "";
    public string WireLabel { get; init; } = "";
    public double Size { get; init; } = 40;
    public Visibility Shown { get; init; } = Visibility.Visible;
    Brush _brush = Brushes.Black;
    public Brush Brush
    {
        get => _brush;
        set { if (ReferenceEquals(_brush, value)) return; _brush = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Brush))); }
    }
}

public sealed class PreviewPlayerVm
{
    public string Title { get; init; } = "";
    public IReadOnlyList<LedVm> StartCoin { get; init; } = Array.Empty<LedVm>();
    public IReadOnlyList<LedVm> Buttons { get; init; } = Array.Empty<LedVm>();
    public int Columns { get; init; } = 3;
}

public sealed class EventVm : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public AnimationEvent Event { get; init; } = null!;
    public string Title => Event.Title;
    string _value = "";
    public string Value
    {
        get => _value;
        set
        {
            _value = value ?? "";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Current)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentBrush)));
        }
    }
    public string Current => _value.Length == 0 ? "No animation" : _value;
    public Brush CurrentBrush => _value.Length == 0 ? MainWindow.Muted : MainWindow.AccentBrush;
}

public sealed class AnimVm
{
    public string Path { get; init; } = "";
    public string Value { get; init; } = "";
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Folder { get; init; } = "";
}

public sealed class PaletteRow
{
    public string Name { get; init; } = "";
    public Brush Brush { get; init; } = Brushes.Black;
    public string Values { get; init; } = "";
}

// ====================================================================== window

public partial class MainWindow : Window
{
    const string AppTitle = "BatLedColours";

    internal static readonly Brush Good = MakeBrush("#4ADE80");
    internal static readonly Brush Bad = MakeBrush("#F87171");
    internal static readonly Brush Warn = MakeBrush("#FBBF24");
    internal static readonly Brush Muted = MakeBrush("#8B93A7");
    internal static readonly Brush AccentBrush = MakeBrush("#2BB7F5");
    internal static readonly Brush TextBrush = MakeBrush("#E8ECF5");
    internal static readonly Brush LineBrush = MakeBrush("#2B3247");
    static readonly Brush OffBrush = MakeBrush("#1A1F2B");
    internal static readonly Brush UnusedPortBrush = MakeBrush("#2B3247");
    static readonly Brush UnknownBrush = MakeBrush("#6B7280");
    static readonly DoubleCollection Dashed = MakeDash();

    readonly AppSettings _settings = AppSettings.Load();
    readonly DispatcherTimer _pathTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };

    ControlsFile _controls = ControlsFile.NewEmpty();
    bool _controlsExists;
    string? _controlsError;
    ColourPalette _palette = ColourPalette.BuiltIn();
    ColorsIni _colorsIni = new();
    EmulatorNames _names = new();
    Cabinet _wiring = Cabinet.Assumed();
    Cabinet _cabinet = Cabinet.Assumed();

    IniFile? _settingsIni;
    bool _animDirty;
    List<EventVm> _events = new();
    List<AnimVm> _anims = new();
    LwaxAnimation? _previewAnim;
    int _previewFrame;
    List<LedVm> _previewLeds = new();
    readonly DispatcherTimer _animTimer = new();

    InputMapFile? _map;
    List<PortVm> _ports = new();
    bool _wiringDirty;
    PortVm? _capturing;
    readonly DispatcherTimer _captureTimer = new() { Interval = TimeSpan.FromSeconds(10) };

    List<GameItem> _games = new();
    SystemItem? _system;
    string? _currentColour;
    Dictionary<string, string>? _clipboard;
    bool _dirty;
    bool _loading = true;

    // The current system's groups, read once and thrown away whenever something changes (big MAME lists are slow to scan).
    Dictionary<string, Dictionary<string, string>>? _groupsCache;
    string? _defaultCache;
    readonly Dictionary<string, Brush> _brushCache = new(StringComparer.OrdinalIgnoreCase);

    static Brush MakeBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    static DoubleCollection MakeDash()
    {
        var d = new DoubleCollection { 2, 2 };
        d.Freeze();
        return d;
    }

    string LedBlinkyFolder => Detector.ResolveLedBlinkyFolder(LedBlinkyBox.Text);
    string RetroBatPath => RetroBatBox.Text.Trim().Trim('"');
    string ControlsPath => LedBlinkyFolder.Length == 0 ? "" : Path.Combine(LedBlinkyFolder, ControlsFile.FileName);
    string PalettePath => LedBlinkyFolder.Length == 0 ? "" : Path.Combine(LedBlinkyFolder, ColourPalette.FileName);

    string RomsFolder
    {
        get
        {
            var custom = RomsBox.Text.Trim().Trim('"');
            if (custom.Length > 0) return custom;
            return RetroBatPath.Length == 0 ? "" : GameScanner.RomsFolder(RetroBatPath, _names);
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        InitAbout();

        ImportBatLedBlinkyPaths();
        LedBlinkyBox.Text = _settings.LedBlinkyFolder;
        RetroBatBox.Text = _settings.RetroBatPath;
        RomsBox.Text = _settings.RomsFolder;
        MameBox.IsChecked = _settings.MameGamesUnderMame;

        if (string.IsNullOrWhiteSpace(LedBlinkyBox.Text)) LedBlinkyBox.Text = Detector.FindLedBlinky() ?? "";
        if (string.IsNullOrWhiteSpace(RetroBatBox.Text)) RetroBatBox.Text = Detector.FindRetroBat() ?? "";

        _pathTimer.Tick += (_, _) =>
        {
            _pathTimer.Stop();
            LoadEverything(keepSystem: true);
        };

        Closing += OnClosing;
        _captureTimer.Tick += (_, _) => StopCapture("Stopped waiting for a button.");
        _animTimer.Tick += (_, _) => NextPreviewFrame();
        LabelSuggestions.Text = "Usual labels: P1B1 to P4B10, P1START, P1COIN, SELECT, EXIT, PAUSE, TRACKBALL.";

        AutoUpdateBox.IsChecked = _settings.CheckForUpdates;
        _loading = false;
        LoadEverything(keepSystem: false);

        if (_settings.CheckForUpdates)
            Loaded += async (_, _) => await CheckForUpdatesAsync(userAsked: false);
    }

    /// <summary>First run: borrow the folders already chosen in BatLedBlinky, if it's installed.</summary>
    void ImportBatLedBlinkyPaths()
    {
        if (!string.IsNullOrWhiteSpace(_settings.LedBlinkyFolder) || !string.IsNullOrWhiteSpace(_settings.RetroBatPath)) return;
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "BatLedBlinky", "settings.json");
            if (!File.Exists(file)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("RetroBatPath", out var rb) && rb.ValueKind == JsonValueKind.String)
                _settings.RetroBatPath = rb.GetString() ?? "";
            if (doc.RootElement.TryGetProperty("LedBlinkyExe", out var lb) && lb.ValueKind == JsonValueKind.String)
                _settings.LedBlinkyFolder = Detector.ResolveLedBlinkyFolder(lb.GetString());
        }
        catch { /* only a convenience */ }
    }

    // ------------------------------------------------------------------ loading

    void SaveSettings()
    {
        _settings.LedBlinkyFolder = LedBlinkyFolder;
        _settings.RetroBatPath = RetroBatPath;
        _settings.RomsFolder = RomsBox.Text.Trim().Trim('"');
        _settings.MameGamesUnderMame = MameBox.IsChecked == true;
        if (_system != null) _settings.LastSystem = _system.Title;
        _settings.Save();
    }

    static void SetStatus(TextBlock target, string text, Brush brush)
    {
        target.Text = text;
        target.Foreground = brush;
    }

    void LoadEverything(bool keepSystem)
    {
        if (!_dirty) LoadControls();
        if (!_wiringDirty) LoadWiring();
        LoadSideFiles();
        if (!_animDirty) LoadAnimations();
        BuildPreviewPanel();
        RefreshSetupStatus();
        RefreshPalette();
        BuildSystems(keepSystem ? _system?.Title : _settings.LastSystem);
        UpdateSaveState();
    }

    void LoadControls()
    {
        ForgetGroups();
        _controlsError = null;
        _controlsExists = false;
        _controls = ControlsFile.NewEmpty();
        var path = ControlsPath;
        if (path.Length == 0 || !File.Exists(path)) return;
        try
        {
            _controls = ControlsFile.Load(path);
            _controlsExists = true;
        }
        catch (Exception ex)
        {
            _controlsError = ex.Message;
            _controls = ControlsFile.NewEmpty();
        }
    }

    void LoadSideFiles()
    {
        _palette = ColourPalette.Load(PalettePath);
        _colorsIni = ColorsIni.Load(LedBlinkyFolder.Length == 0 ? null : Path.Combine(LedBlinkyFolder, ColorsIni.FileName));
        _names = EmulatorNames.Load(Detector.LooksLikeRetroBat(RetroBatPath) ? RetroBatPath : null);
        _wiring = Cabinet.Load(LedBlinkyFolder.Length == 0 ? null : Path.Combine(LedBlinkyFolder, Cabinet.FileName), _controls);
        BuildCabinet();
    }

    /// <summary>The cabinet to draw: read from the wiring, or as the user set it up by hand on the Setup tab.</summary>
    void BuildCabinet()
    {
        var spec = _settings.Cabinet;
        _cabinet = spec.Manual ? Cabinet.FromSpec(spec, _wiring.FromWiring ? _wiring : null) : _wiring;
        _controls.WiringCodes = _cabinet.AllCodes;
        _controls.WiringIsAuthoritative = _wiring.FromWiring;
        FillCabinetForm();
        RefreshCabinetSummary();
    }

    bool _fillingForm;

    void FillCabinetForm()
    {
        _fillingForm = true;
        try
        {
            var spec = _settings.Cabinet.Manual ? _settings.Cabinet.Clamped() : CabinetSpec.From(_cabinet);
            ManualCabinetBox.IsChecked = _settings.Cabinet.Manual;
            PlayersSlider.Value = spec.Players;
            PlayersValue.Text = spec.Players.ToString();
            var rows = PlayerRows();
            for (int i = 0; i < rows.Length; i++)
            {
                var ps = spec.PlayerList[i];
                rows[i].Slider.Value = ps.Buttons;
                rows[i].Value.Text = ps.Buttons + (ps.Buttons == 1 ? " button" : " buttons");
                rows[i].Start.IsChecked = ps.Start;
                rows[i].Coin.IsChecked = ps.Coin;
                rows[i].Row.Visibility = i < spec.Players ? Visibility.Visible : Visibility.Collapsed;
            }
            MenuButtonsBox.Text = string.Join(", ", spec.MenuButtons);
            CabinetForm.IsEnabled = _settings.Cabinet.Manual;
            CabinetForm.Opacity = _settings.Cabinet.Manual ? 1 : 0.55;
        }
        finally { _fillingForm = false; }
    }

    (Grid Row, Slider Slider, TextBlock Value, CheckBox Start, CheckBox Coin)[] PlayerRows() => new[]
    {
        (PlayerRow1, Buttons1Slider, Buttons1Value, Start1Box, Coin1Box),
        (PlayerRow2, Buttons2Slider, Buttons2Value, Start2Box, Coin2Box),
        (PlayerRow3, Buttons3Slider, Buttons3Value, Start3Box, Coin3Box),
        (PlayerRow4, Buttons4Slider, Buttons4Value, Start4Box, Coin4Box),
    };

    void RefreshCabinetSummary()
    {
        var players = _cabinet.Players;
        string text;
        if (players.Count == 0) text = "No player buttons.";
        else
        {
            var sizes = players.Select(p => p.Buttons.Count).Distinct().ToList();
            text = $"{players.Count} player{(players.Count == 1 ? "" : "s")}, " +
                   (sizes.Count == 1 ? $"{sizes[0]} buttons each" : string.Join(" / ", players.Select(p => p.Buttons.Count)) + " buttons");
            bool start = players.All(p => p.Start != null), coin = players.All(p => p.Coin != null);
            if (start && coin) text += ", with Start and Coin";
            else if (start) text += ", with Start";
            else if (coin) text += ", with Coin";
        }
        if (_cabinet.SystemButtons.Count > 0)
            text += ". Menu buttons: " + string.Join(", ", _cabinet.SystemButtons.Select(b => b.Label));
        text += ".";

        var unwired = _cabinet.Unwired.Select(Describe).ToList();
        var unwiredText = unwired.Count == 0 ? "" :
            $"  LEDBlinky's wiring has no input codes for {JoinShort(unwired)}, so LEDBlinky can't light " +
            (unwired.Count == 1 ? "it" : "them") + " in games yet. Give each one its key in LEDBlinky's configuration " +
            "wizard (the key your encoder sends for it), then press Reload from disk.";

        if (_settings.Cabinet.Manual)
            SetStatus(CabinetSummary, "Set up by hand: " + text + unwiredText, unwired.Count > 0 ? Warn : Good);
        else if (_wiring.FromWiring)
            SetStatus(CabinetSummary, "\u2713  From your LEDBlinky wiring: " + text + unwiredText, unwired.Count > 0 ? Warn : Good);
        else
            SetStatus(CabinetSummary,
                "LEDBlinkyInputMap.xml wasn't found, so a 2-player, 6-button panel is drawn. Run LEDBlinky's configuration " +
                "wizard on the cabinet (LEDBlinky needs that file to light anything), or set your cabinet up by hand below.", Warn);
    }

    static string Describe(CabControl c)
    {
        var p = ControlNames.FromLabel(c.Control);
        return p?.Kind switch
        {
            ControlKind.Button => $"Player {p.Player} button {p.Index}",
            ControlKind.Start => $"Player {p.Player} Start",
            ControlKind.Coin => $"Player {p.Player} Coin",
            _ => c.Label
        };
    }

    /// <summary>"Player 3 buttons 1-4, Player 4 buttons 1-4 and Configure", rather than nine separate names.</summary>
    static string JoinShort(List<string> names)
    {
        var grouped = new List<string>();
        foreach (var g in names.GroupBy(n => n.Contains(" button ") ? n[..n.IndexOf(" button ")] : n))
        {
            var items = g.ToList();
            if (items.Count > 1 && items[0].Contains(" button "))
            {
                var nums = items.Select(i => int.Parse(i[(i.LastIndexOf(' ') + 1)..])).OrderBy(n => n).ToList();
                bool run = nums.Zip(nums.Skip(1), (a, b) => b - a).All(d => d == 1);
                grouped.Add($"{g.Key} buttons " + (run ? $"{nums.First()}-{nums.Last()}" : string.Join(", ", nums)));
            }
            else grouped.AddRange(items);
        }
        return grouped.Count == 1 ? grouped[0] : string.Join(", ", grouped.Take(grouped.Count - 1)) + " and " + grouped[^1];
    }

    void CabinetForm_Changed(object sender, RoutedEventArgs e) => ApplyCabinetForm();

    void CabinetSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // Sliders fire while the window is still being built, before the other controls exist.
        if (PlayersValue == null || PlayerRow4 == null || Buttons4Value == null || Coin4Box == null) return;
        PlayersValue.Text = ((int)PlayersSlider.Value).ToString();
        var rows = PlayerRows();
        for (int i = 0; i < rows.Length; i++)
        {
            int n = (int)rows[i].Slider.Value;
            rows[i].Value.Text = n + (n == 1 ? " button" : " buttons");
            rows[i].Row.Visibility = i < (int)PlayersSlider.Value ? Visibility.Visible : Visibility.Collapsed;
        }
        ApplyCabinetForm();
    }

    void MenuButtonsBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyCabinetForm();

    void ApplyCabinetForm()
    {
        if (_loading || _fillingForm || PlayerRow4 == null) return;
        bool manual = ManualCabinetBox.IsChecked == true;
        if (manual && !_settings.Cabinet.Manual)
        {
            // Switching to by-hand starts from what's shown now, so nothing jumps.
            _settings.Cabinet = CabinetSpec.From(_cabinet);
        }
        _settings.Cabinet.Manual = manual;
        if (manual)
        {
            _settings.Cabinet.Players = (int)PlayersSlider.Value;
            _settings.Cabinet.PlayerList = PlayerRows().Select(r => new PlayerSpec
            {
                Buttons = (int)r.Slider.Value,
                Start = r.Start.IsChecked == true,
                Coin = r.Coin.IsChecked == true,
            }).ToList();
            _settings.Cabinet.MenuButtons = MenuButtonsBox.Text.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }
        _cabinet = manual ? Cabinet.FromSpec(_settings.Cabinet, _wiring.FromWiring ? _wiring : null) : _wiring;
        _controls.WiringCodes = _cabinet.AllCodes;
        _controls.WiringIsAuthoritative = _wiring.FromWiring;
        CabinetForm.IsEnabled = manual;
        CabinetForm.Opacity = manual ? 1 : 0.55;
        if (!manual) FillCabinetForm();
        RefreshCabinetSummary();
        foreach (var g in _games) RefreshGame(g);
        ShowEditor();
        BuildPreviewPanel();
    }

    void RefreshSetupStatus()
    {
        var lb = LedBlinkyFolder;
        if (lb.Length == 0) SetStatus(LedBlinkyStatus, "Choose your LEDBlinky folder, or press Find it.", Muted);
        else if (!Directory.Exists(lb)) SetStatus(LedBlinkyStatus, "\u2717  That folder doesn't exist.", Bad);
        else if (Detector.LooksLikeLedBlinky(lb)) SetStatus(LedBlinkyStatus, "\u2713  Found LEDBlinky", Good);
        else SetStatus(LedBlinkyStatus, "\u2717  No LEDBlinky.exe in that folder.", Bad);

        if (_controlsError != null)
            SetStatus(ControlsStatus, "\u2717  LEDBlinkyControls.xml couldn't be read, so nothing will be saved: " + _controlsError, Bad);
        else if (_controlsExists)
        {
            int games = _controls.EmulatorNames.Sum(e => _controls.GroupNames(e).Count);
            SetStatus(ControlsStatus,
                $"\u2713  LEDBlinkyControls.xml: {_controls.EmulatorNames.Count} emulators, {games} games or defaults set up", Good);
        }
        else if (Directory.Exists(lb))
            SetStatus(ControlsStatus, "No LEDBlinkyControls.xml yet. It will be created the first time you save.", Warn);
        else SetStatus(ControlsStatus, "", Muted);

        SetStatus(PaletteStatus, _palette.FromFile
            ? $"\u2713  Color-RGB.ini: {_palette.Colours.Count} colours" + (_colorsIni.Count > 0 ? $"   \u00b7   Colors.ini: {_colorsIni.Count} MAME games" : "")
            : "Color-RGB.ini not found, so LEDBlinky's usual colour names are shown.", _palette.FromFile ? Good : Warn);

        SetStatus(WiringStatus, _wiring.FromWiring
            ? "\u2713  LEDBlinkyInputMap.xml: your wiring, so the app knows which LED each button is"
            : "LEDBlinkyInputMap.xml not found. LEDBlinky's configuration wizard makes it; without it the app can still " +
              "colour games that already have layouts, and MAME games, but can't make new default layouts.",
            _wiring.FromWiring ? Good : Warn);

        var rb = RetroBatPath;
        if (rb.Length == 0) SetStatus(RetroBatStatus, "Choose your RetroBat folder, or press Find it.", Muted);
        else if (Detector.LooksLikeRetroBat(rb)) SetStatus(RetroBatStatus, "\u2713  Found RetroBat", Good);
        else SetStatus(RetroBatStatus, "\u2717  That doesn't look like RetroBat (no 'emulationstation' folder inside).", Bad);

        SetStatus(NamesStatus, _names.Source != null
            ? "\u2713  Using the emulator names from your BatLedBlinky setup"
            : "BatLedBlinky's hooks aren't installed in this RetroBat, so its default emulator names are used.",
            _names.Source != null ? Good : Muted);

        var roms = RomsFolder;
        if (roms.Length == 0) SetStatus(RomsStatus, "", Muted);
        else if (Directory.Exists(roms)) SetStatus(RomsStatus, "\u2713  Reading games from " + roms, Good);
        else SetStatus(RomsStatus, "\u2717  No roms folder at " + roms, Bad);
    }

    // ------------------------------------------------------------------ colours

    Brush BrushFor(string? colour)
    {
        if (string.IsNullOrWhiteSpace(colour)) return OffBrush;
        if (_brushCache.TryGetValue(colour, out var cached)) return cached;
        var made = MakeColourBrush(colour);
        _brushCache[colour] = made;
        return made;
    }

    Brush MakeColourBrush(string colour)
    {
        var c = _palette.Find(colour);
        if (c != null)
        {
            if (c.IsOff) return OffBrush;
            var (r, g, b) = c.ToScreen();
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
        var parts = colour.Split(',');
        if (parts.Length == 3 && parts.All(x => int.TryParse(x.Trim(), out _))) // "r,g,b" written straight into the file
        {
            var (r, g, b) = new LedColour("x", int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2])).ToScreen();
            if (r == 0 && g == 0 && b == 0) return OffBrush;
            var rgb = new SolidColorBrush(Color.FromRgb(r, g, b));
            rgb.Freeze();
            return rgb;
        }
        if (int.TryParse(colour, out var level)) // a plain intensity, for single-colour LEDs
        {
            var v = (byte)Math.Clamp(level * 255 / LedColour.Max, 0, 255);
            var brush = new SolidColorBrush(Color.FromRgb(v, v, v));
            brush.Freeze();
            return brush;
        }
        return UnknownBrush;
    }

    void RefreshPalette()
    {
        _brushCache.Clear();
        PaletteList.ItemsSource = _palette.Colours.Select(c => new PaletteRow
        {
            Name = c.Name,
            Brush = c.IsOff ? OffBrush : BrushFor(c.Name),
            Values = $"{c.R,2}, {c.G,2}, {c.B,2}"
        }).ToList();
        PaletteSource.Text = _palette.FromFile
            ? "From " + PalettePath
            : "Color-RGB.ini wasn't found, so these are LEDBlinky's usual colour names.";

        if (_currentColour == null || _palette.Find(_currentColour) == null)
            _currentColour = _palette.Colours.FirstOrDefault(c => !c.IsOff)?.Name ?? _palette.Colours.FirstOrDefault()?.Name;

        PalettePanel.Children.Clear();
        foreach (var c in _palette.Colours)
        {
            var rb = new RadioButton
            {
                Content = c.Name,
                GroupName = "Palette",
                Tag = c.IsOff ? OffBrush : BrushFor(c.Name),
                Style = (Style)FindResource("SwatchButton"),
                IsChecked = string.Equals(c.Name, _currentColour, StringComparison.OrdinalIgnoreCase),
            };
            rb.Checked += (_, _) => _currentColour = c.Name;
            PalettePanel.Children.Add(rb);
        }
    }

    // ------------------------------------------------------------------ systems and games

    string TargetFor(string sentAs) =>
        MameBox.IsChecked == true && EmulatorNames.IsMameFamily(sentAs) ? "MAME" : sentAs;

    bool IsMame(string emu) => _controls.IsMame(emu);

    void BuildSystems(string? select)
    {
        var items = new List<SystemItem>();
        var roms = RomsFolder;
        if (roms.Length > 0 && Directory.Exists(roms))
        {
            foreach (var s in GameScanner.ListSystems(roms, _names))
            {
                if (string.IsNullOrWhiteSpace(s.EmulatorName)) continue;
                var target = TargetFor(s.EmulatorName);
                var sub = string.Equals(s.System, target, StringComparison.OrdinalIgnoreCase)
                    ? "LEDBlinky: " + target
                    : "LEDBlinky: " + target + (string.Equals(s.EmulatorName, target, StringComparison.Ordinal) ? "" : "  (sent as " + s.EmulatorName + ")");
                items.Add(new SystemItem { Title = s.System, Subtitle = sub, System = s.System, SentAs = s.EmulatorName, TargetEmu = target, Folder = s.Folder });
            }
        }

        // Emulators LEDBlinky already knows about that no roms folder covers, so their games can still be changed.
        foreach (var emu in _controls.EmulatorNames)
        {
            if (items.Any(i => string.Equals(i.TargetEmu, emu, StringComparison.OrdinalIgnoreCase))) continue;
            bool all = emu.Equals(ControlsFile.AllEmulators, StringComparison.OrdinalIgnoreCase);
            items.Add(new SystemItem
            {
                Title = all ? "All other emulators" : emu,
                Subtitle = all ? "LEDBlinky: OTHER (used when a system has no default)" : "In LEDBlinky only",
                System = emu, SentAs = emu, TargetEmu = emu
            });
        }

        SystemsList.ItemsSource = items;
        var pick = items.FirstOrDefault(i => string.Equals(i.Title, select, StringComparison.OrdinalIgnoreCase)) ?? items.FirstOrDefault();
        if (pick != null) SystemsList.SelectedItem = pick;
        else
        {
            _system = null;
            _games = new();
            ApplyGameFilter();
            GamesTitle.Text = "Games";
            GamesSubtitle.Text = "Set up your folders on the Setup tab first.";
        }
    }

    void SystemsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _system = SystemsList.SelectedItem as SystemItem;
        LoadGames();
    }

    void LoadGames()
    {
        _games = new List<GameItem>();
        if (_system == null)
        {
            ApplyGameFilter();
            return;
        }

        var target = _system.TargetEmu;
        ForgetGroups();
        var groups = Groups();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        _games.Add(new GameItem { Rom = DefaultGroup(target), DisplayName = "Default", IsDefault = true });

        if (_system.Folder != null)
        {
            foreach (var g in GameScanner.ListGames(_system.Folder))
            {
                if (!seen.Add(g.Rom) || ControlsFile.IsDefaultName(g.Rom)) continue;
                _games.Add(new GameItem { Rom = g.Rom, DisplayName = g.DisplayName });
            }
        }

        foreach (var name in groups.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            if (ControlsFile.IsDefaultName(name) || !seen.Add(name)) continue;
            _games.Add(new GameItem { Rom = name, DisplayName = name, OnlyInLedBlinky = true });
        }

        foreach (var g in _games) RefreshGame(g);

        GamesTitle.Text = _system.Title;
        int own = _games.Count(g => g.HasOwn && !g.IsDefault);
        GamesSubtitle.Text = $"{_games.Count - 1} games, {own} with their own colours";
        ApplyGameFilter();
        if (GamesList.Items.Count > 0) GamesList.SelectedIndex = 0;
    }

    string DefaultGroup(string target) => _controls.DefaultGroupName(target) ?? ControlsFile.NewDefaultGroupName;

    Dictionary<string, Dictionary<string, string>> Groups()
    {
        if (_groupsCache == null)
        {
            _groupsCache = _system == null
                ? new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
                : _controls.AllGroups(_system.TargetEmu);
            _defaultCache = _groupsCache.Keys.FirstOrDefault(ControlsFile.IsDefaultName);
        }
        return _groupsCache;
    }

    void ForgetGroups()
    {
        _groupsCache = null;
        _defaultCache = null;
    }

    /// <summary>The colours LEDBlinky will use for a game, and where they come from.</summary>
    Dictionary<string, string> Effective(GameItem g, out bool own, out string source)
    {
        var target = _system!.TargetEmu;
        var groups = Groups();
        var defName = _defaultCache;

        if (g.IsDefault)
        {
            own = defName != null;
            source = own ? "default" : "none";
            if (defName == null) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return new Dictionary<string, string>(groups[defName], StringComparer.OrdinalIgnoreCase);
        }

        if (groups.TryGetValue(g.Rom, out var mine))
        {
            own = true;
            source = "Own colours";
            return new Dictionary<string, string>(mine, StringComparer.OrdinalIgnoreCase);
        }

        own = false;
        if (IsMame(target) && _colorsIni.For(g.Rom) is { } ini)
        {
            source = "Original cabinet colours (Colors.ini)";
            return ini;
        }
        if (defName != null && groups.TryGetValue(defName, out var def))
        {
            source = "Uses the default";
            return new Dictionary<string, string>(def, StringComparer.OrdinalIgnoreCase);
        }
        var other = _controls.AllEmulatorsDefault();
        if (!IsMame(target) && other != null && !target.Equals(ControlsFile.AllEmulators, StringComparison.OrdinalIgnoreCase))
        {
            source = "Uses the all-emulators default";
            return _controls.GetColours(ControlsFile.AllEmulators, other);
        }
        source = "No colours yet";
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    void RefreshGame(GameItem g)
    {
        var colours = Effective(g, out var own, out var source);
        var first = _cabinet.Players.FirstOrDefault();
        var preview = (first == null ? Enumerable.Empty<CabControl>() : first.All).Take(8)
            .Select(c => colours.TryGetValue(c.Control, out var v) ? BrushFor(v) : OffBrush)
            .ToArray();
        g.Update(own, source, preview);
    }

    void ApplyGameFilter()
    {
        IEnumerable<GameItem> list = _games;
        var q = SearchBox.Text.Trim();
        if (q.Length > 0)
            list = list.Where(g => g.IsDefault ||
                                   g.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                   g.Rom.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (OwnOnlyBox.IsChecked == true) list = list.Where(g => g.IsDefault || g.HasOwn);
        GamesList.ItemsSource = list.ToList();
    }

    void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyGameFilter();
    void OwnOnly_Changed(object sender, RoutedEventArgs e) => ApplyGameFilter();

    void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        GamesList.SelectAll();
        // "Select all" means all the games: leave the default out so one paint doesn't change both.
        var def = GamesList.Items.OfType<GameItem>().FirstOrDefault(g => g.IsDefault);
        if (def != null) GamesList.SelectedItems.Remove(def);
    }

    List<GameItem> Selected => GamesList.SelectedItems.OfType<GameItem>().ToList();

    void GamesList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowEditor();

    // ------------------------------------------------------------------ the editor

    void ShowEditor()
    {
        var sel = Selected;
        bool any = sel.Count > 0 && _system != null && _controlsError == null;
        PanelArea.IsEnabled = any;
        ActionsPanel.IsEnabled = any;
        PasteButton.IsEnabled = any && _clipboard != null;
        UseDefaultButton.IsEnabled = any && sel.Any(g => !g.IsDefault && g.HasOwn);
        WarningBox.Visibility = Visibility.Collapsed;

        if (_controlsError != null)
        {
            EditorTitle.Text = "LEDBlinkyControls.xml couldn't be read";
            EditorSubtitle.Text = "Nothing can be changed until it is fixed. See the Setup tab.";
        }

        if (!any)
        {
            if (_controlsError == null)
            {
                EditorTitle.Text = "Nothing selected";
                EditorSubtitle.Text = "Pick one game, several games, or the default for a whole system.";
            }
            ShowButtons(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
            return;
        }

        var first = sel[0];
        var colours = Effective(first, out _, out var source);
        var target = _system!.TargetEmu;

        if (sel.Count == 1)
        {
            EditorTitle.Text = first.IsDefault ? $"Default for {_system.Title}" : first.DisplayName;
            EditorSubtitle.Text = first.IsDefault
                ? $"Every {_system.Title} game without its own colours uses these. Saved under \"{target}\" in LEDBlinky."
                : $"{first.Rom}  \u00b7  {Describe(source)}";
        }
        else
        {
            EditorTitle.Text = $"{sel.Count} games selected";
            EditorSubtitle.Text = $"Showing {first.DisplayName}. Anything you paint changes all {sel.Count} games.";
        }

        if (_controls.NeedsDefaultLayout(target) && !target.Equals(ControlsFile.AllEmulators, StringComparison.OrdinalIgnoreCase))
        {
            WarningText.Text =
                $"\"{target}\" has no default layout in LEDBlinky yet, so games you haven't painted won't light their " +
                "buttons. The app can make one now for every button on your cabinet, with starter colours to repaint.";
            WarningBox.Visibility = Visibility.Visible;
        }

        ShowButtons(colours);
    }

    static string Describe(string source) => source switch
    {
        "Own colours" => "Has its own colours",
        "Uses the default" => "Uses the system default until you paint it",
        "Uses the all-emulators default" => "Uses LEDBlinky's all-emulators default (OTHER) until you paint it",
        "No colours yet" => "No colours yet: LEDBlinky won't light anything for it until you paint it or set a default",
        _ => source
    };

    void ShowButtons(Dictionary<string, string> colours)
    {
        var unwiredSet = new HashSet<string>(_cabinet.Unwired.Select(c => c.Control), StringComparer.OrdinalIgnoreCase);

        CabButtonVm Make(string control, string label, double size)
        {
            bool used = colours.TryGetValue(control, out var colour);
            bool unwired = unwiredSet.Contains(control);
            var face = used ? BrushFor(colour) : OffBrush;
            bool lit = used && !ReferenceEquals(face, OffBrush);
            return new CabButtonVm
            {
                Control = control,
                Label = label,
                Size = size,
                Face = face,
                Glow = lit ? face : Brushes.Transparent,
                GlowOpacity = lit ? 0.35 : 0,
                Ring = unwired ? Warn : used ? LineBrush : Muted,
                Dash = used && !unwired ? null : Dashed,
                ShineOpacity = lit ? 0.55 : 0.08,
                ColourName = used ? (string.IsNullOrEmpty(colour) ? "(blank)" : colour!) : "not used",
                Tip = control + (used ? " = " + (string.IsNullOrEmpty(colour) ? "(blank)" : colour) : "  (not used)") +
                      (unwired ? "\nNot wired in LEDBlinky yet (no input codes), so it won't light. See the Setup tab." : "") +
                      "\nClick to paint, right-click for not used",
            };
        }

        var players = _cabinet.Players.Select(p => new PlayerVm
        {
            Title = "PLAYER " + p.Number,
            StartCoin = new[] { p.Start, p.Coin }.OfType<CabControl>().Select(c => Make(c.Control, c.Label, 40)).ToList(),
            Buttons = BottomUp(p.Buttons.Select(b => Make(b.Control, b.Label, 58)).ToList(), ColumnsFor(p.Buttons.Count),
                () => new CabButtonVm { Size = 58, Shown = Visibility.Hidden }),
            Columns = ColumnsFor(p.Buttons.Count),
        }).ToList();
        PlayersPanel.Tag = players.Count <= 1 ? 1 : 2;
        PlayersPanel.ItemsSource = players;

        MenuButtons.ItemsSource = _cabinet.SystemButtons.Select(b => Make(b.Control, b.Label.ToUpperInvariant(), 40)).ToList();
        MenuStrip.Visibility = _cabinet.SystemButtons.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var standard = new HashSet<string>(_cabinet.All.Select(c => c.Control), StringComparer.OrdinalIgnoreCase);
        var extras = colours.Keys.Where(k => !standard.Contains(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .Select(k => Make(k, k, 40)).ToList();
        ExtraButtons.ItemsSource = extras;
        ExtraArea.Visibility = extras.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Changes every selected game. <paramref name="change"/> gets a game's current colours and returns what to set
    /// (null = not used). A game without its own colours first gets a full copy of what it shows now, so the
    /// buttons you didn't touch keep the colours they had.
    /// </summary>
    void ApplyToSelected(Func<Dictionary<string, string>, Dictionary<string, string?>> change)
    {
        if (_system == null || _controlsError != null) return;
        var target = _system.TargetEmu;
        var sel = Selected;
        if (sel.Count == 0) return;

        foreach (var g in sel)
        {
            var current = Effective(g, out var own, out _);
            var changes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (!own)
                foreach (var (k, v) in current) changes[k] = v;
            foreach (var (k, v) in change(current)) changes[k] = v;
            if (changes.Count == 0) continue;

            var group = g.IsDefault ? DefaultGroup(target) : g.Rom;
            _controls.SetColours(target, group, changes, g.IsDefault ? null : g.DisplayName);
            ForgetGroups();
        }

        AfterChange(sel.Any(g => g.IsDefault));
    }

    void AfterChange(bool defaultChanged)
    {
        _dirty = true;
        ForgetGroups();
        // A change to the default shows up in every game that uses it, so redraw them all; otherwise just the selection.
        foreach (var g in defaultChanged ? _games : Selected) RefreshGame(g);
        if (_system != null)
            GamesSubtitle.Text = $"{_games.Count - 1} games, {_games.Count(g => g.HasOwn && !g.IsDefault)} with their own colours";
        ShowEditor();
        UpdateSaveState();
    }

    void CabButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CabButtonVm vm } || _currentColour == null) return;
        var colour = _currentColour;
        ApplyToSelected(_ => new Dictionary<string, string?> { [vm.Control] = colour });
        Footer($"{vm.Control} set to {colour}");
    }

    void CabButton_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CabButtonVm vm }) return;
        e.Handled = true;
        ApplyToSelected(_ => new Dictionary<string, string?> { [vm.Control] = null });
        Footer($"{vm.Control} marked as not used");
    }

    void PaintAll_Click(object sender, RoutedEventArgs e)
    {
        if (_currentColour == null) return;
        var colour = _currentColour;
        ApplyToSelected(_ =>
        {
            var d = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in _cabinet.Players.SelectMany(p => p.Buttons)) d[b.Control] = colour;
            return d;
        });
        Footer($"All {_cabinet.ButtonCount} player buttons set to {colour}");
    }

    void MirrorP1_Click(object sender, RoutedEventArgs e)
    {
        var others = _cabinet.Players.Where(p => p.Number != 1).ToList();
        if (others.Count == 0) { Footer("Your cabinet has only one player."); return; }
        ApplyToSelected(current =>
        {
            var d = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var p1 = _cabinet.Players.FirstOrDefault(p => p.Number == 1);
            if (p1 == null) return d;
            foreach (var other in others)
                foreach (var c in other.All)
                {
                    var source = ControlNames.ForPlayer(c.Control, 1);
                    if (source == null) continue;
                    d[c.Control] = current.TryGetValue(source, out var v) ? v : null;
                }
            return d;
        });
        Footer("The other players now match Player 1");
    }

    void CopyLayout_Click(object sender, RoutedEventArgs e)
    {
        var first = Selected.FirstOrDefault();
        if (first == null || _system == null) return;
        _clipboard = Effective(first, out _, out _);
        PasteButton.IsEnabled = true;
        Footer($"Copied the layout of {(first.IsDefault ? "the default" : first.DisplayName)}. Select other games and press Paste layout.");
    }

    void PasteLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_clipboard == null) return;
        var layout = _clipboard;
        ApplyToSelected(current =>
        {
            var d = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in current.Keys) d[k] = null;
            foreach (var (k, v) in layout) d[k] = v;
            return d;
        });
        Footer($"Pasted the layout onto {Selected.Count} game(s)");
    }

    void UseDefault_Click(object sender, RoutedEventArgs e)
    {
        if (_system == null) return;
        var games = Selected.Where(g => !g.IsDefault && g.HasOwn).ToList();
        if (games.Count == 0) return;
        if (games.Count > 1 && MessageBox.Show(
                $"Remove the own colours of {games.Count} games, so they use the default again?",
                AppTitle, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        foreach (var g in games) _controls.RemoveGroup(_system.TargetEmu, g.Rom);
        AfterChange(false);
        Footer($"{games.Count} game(s) back on the default");
    }

    // ------------------------------------------------------------------ default layouts

    /// <summary>Starter colours for a new default: a different colour per button column, white Start and Coin.</summary>
    Dictionary<string, string> StarterColours()
    {
        string Pick(params string[] wanted) =>
            wanted.Select(w => _palette.Find(w)?.Name).FirstOrDefault(n => n != null)
            ?? _palette.Colours.FirstOrDefault(c => !c.IsOff)?.Name ?? "White";

        var cycle = new[] { Pick("Red"), Pick("Yellow"), Pick("Green"), Pick("Blue"), Pick("Purple", "Magenta"), Pick("Orange"),
                            Pick("Cyan"), Pick("White") };
        var white = Pick("White");
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _cabinet.Players)
        {
            for (int i = 0; i < p.Buttons.Count; i++) result[p.Buttons[i].Control] = cycle[i % cycle.Length];
            if (p.Start != null) result[p.Start.Control] = white;
            if (p.Coin != null) result[p.Coin.Control] = white;
        }
        foreach (var b in _cabinet.SystemButtons) result[b.Control] = white;
        return result;
    }

    /// <summary>Makes a default layout for one emulator. Returns a line for the footer, or null if it already had one.</summary>
    string? CreateDefaultFor(string target)
    {
        if (_controls.DefaultGroupName(target) != null) return null;
        var colours = StarterColours();

        // Only buttons this cabinet's own LEDBlinky files give input codes for: a button without them can't
        // light, and codes are never guessed because every cabinet is wired differently.
        var missing = new HashSet<string>(_controls.ControlsWithoutCodes(target, colours.Keys), StringComparer.OrdinalIgnoreCase);
        foreach (var m in missing) colours.Remove(m);
        var left = _cabinet.All.Where(c => missing.Contains(c.Control)).Select(Describe).ToList();

        if (colours.Count == 0)
            return $"Couldn't make a default for {target}: none of your buttons has input codes in LEDBlinky's wiring " +
                   "(LEDBlinkyInputMap.xml). Run LEDBlinky's configuration wizard first.";

        _controls.CreateDefaultLayout(target, colours);
        ForgetGroups();
        _dirty = true;
        return $"Made a default layout for {target}." +
               (left.Count > 0 ? $" Left out {JoinShort(left)}: not wired in LEDBlinky yet." : "");
    }

    void CreateDefault_Click(object sender, RoutedEventArgs e)
    {
        if (_system == null || _controlsError != null) return;
        var msg = CreateDefaultFor(_system.TargetEmu);
        LoadGames();
        UpdateSaveState();
        var def = GamesList.Items.OfType<GameItem>().FirstOrDefault(g => g.IsDefault);
        if (def != null) GamesList.SelectedItem = def;
        Footer((msg ?? "It already has a default.") + " Repaint it, then Save to LEDBlinky.");
    }

    void CreateAllDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_controlsError != null) return;
        var targets = (SystemsList.ItemsSource as IEnumerable<SystemItem> ?? Enumerable.Empty<SystemItem>())
            .Where(i => i.Folder != null)
            .Select(i => i.TargetEmu)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(t => _controls.NeedsDefaultLayout(t))
            .ToList();
        if (targets.Count == 0)
        {
            SetStatus(DefaultsStatus, "\u2713  Every system already has a default layout (MAME doesn't need one).", Good);
            return;
        }
        if (MessageBox.Show(
                $"Make default layouts for {targets.Count} system(s)?\n\n{string.Join(", ", targets)}\n\n" +
                $"Each gets all {_cabinet.All.Count()} buttons of your cabinet with starter colours. Nothing is saved until you press Save to LEDBlinky.",
                AppTitle, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        var problems = new List<string>();
        foreach (var t in targets)
        {
            var msg = CreateDefaultFor(t);
            if (msg != null && (msg.Contains("Left out") || msg.StartsWith("Couldn't"))) problems.Add(t);
        }
        LoadGames();
        UpdateSaveState();
        SetStatus(DefaultsStatus,
            $"\u2713  Made {targets.Count} default layout(s). Repaint them on the Games tab, then Save to LEDBlinky." +
            (problems.Count > 0 ? " Buttons with no input codes in LEDBlinky's wiring were left out (see Your cabinet above)." : ""),
            problems.Count > 0 ? Warn : Good);
    }

    // ------------------------------------------------------------------ saving

    void UpdateSaveState()
    {
        SaveButton.IsEnabled = _dirty && _controlsError == null;
        DiscardButton.IsEnabled = _dirty;

        if (_controlsError != null)
        {
            StatusPillText.Text = "Controls file unreadable";
            StatusPillText.Foreground = Bad;
        }
        else if (!Directory.Exists(LedBlinkyFolder))
        {
            StatusPillText.Text = "LEDBlinky not found";
            StatusPillText.Foreground = Bad;
        }
        else if (_dirty)
        {
            StatusPillText.Text = "Unsaved changes";
            StatusPillText.Foreground = Warn;
        }
        else
        {
            StatusPillText.Text = "All saved";
            StatusPillText.Foreground = Good;
        }
    }

    bool SaveNow()
    {
        if (_controlsError != null) return false;
        var folder = LedBlinkyFolder;
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            Info("Choose your LEDBlinky folder on the Setup tab first.");
            Tabs.SelectedItem = SetupTab;
            return false;
        }

        try
        {
            var backup = _controls.Save(ControlsPath, AppSettings.BackupDir);
            _controlsExists = true;
            _dirty = false;
            UpdateSaveState();
            RefreshSetupStatus();
            Footer(backup == null
                ? "Saved. LEDBlinkyControls.xml was created."
                : "Saved. The previous version is in the backups folder: " + Path.GetFileName(backup));
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Couldn't save LEDBlinkyControls.xml:\n\n" + ex.Message +
                            "\n\nIf LEDBlinky's Controls Editor is open, close it and try again.",
                AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    void Save_Click(object sender, RoutedEventArgs e) => SaveNow();

    void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (!_dirty) return;
        if (MessageBox.Show("Throw away the changes you haven't saved?", AppTitle,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _dirty = false;
        LoadEverything(keepSystem: true);
        Footer("Changes discarded");
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_animDirty)
        {
            var answer = MessageBox.Show("Save your animation choices to LEDBlinky before closing?", AppTitle,
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !SaveAnimNow()))
            {
                e.Cancel = true;
                return;
            }
        }
        if (_wiringDirty)
        {
            var answer = MessageBox.Show("Save your wiring changes (LEDBlinkyInputMap.xml) before closing?", AppTitle,
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !SaveWiringNow()))
            {
                e.Cancel = true;
                return;
            }
        }
        if (_dirty)
        {
            var answer = MessageBox.Show("Save your colour changes to LEDBlinky before closing?", AppTitle,
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !SaveNow()))
            {
                e.Cancel = true;
                return;
            }
        }
        SaveSettings();
    }

    /// <summary>How many buttons go in one row of a player's area: one row up to 4, otherwise two rows.</summary>
    static int ColumnsFor(int buttons) => buttons <= 4 ? Math.Max(1, buttons) : (buttons + 1) / 2;

    /// <summary>
    /// Orders buttons for a grid filled top to bottom so that button 1 starts the bottom row, as on most
    /// panels: with 6 buttons, 4 5 6 on top and 1 2 3 underneath. A short last row is padded with gaps.
    /// </summary>
    static List<T> BottomUp<T>(List<T> buttons, int columns, Func<T> gap)
    {
        if (columns <= 0 || buttons.Count <= columns) return buttons;
        var rows = new List<List<T>>();
        for (int i = 0; i < buttons.Count; i += columns)
        {
            var row = buttons.Skip(i).Take(columns).ToList();
            while (row.Count < columns) row.Add(gap());
            rows.Add(row);
        }
        rows.Reverse();
        return rows.SelectMany(r => r).ToList();
    }

    // ------------------------------------------------------------------ animations tab

    string SettingsIniPath => LedBlinkyFolder.Length == 0 ? "" : Path.Combine(LedBlinkyFolder, LedBlinkySettings.FileName);

    bool _fillingBrowse;

    static string Seconds(int n) => n == 1 ? "1 second" : n + " seconds";

    void LoadBrowseSettings()
    {
        _fillingBrowse = true;
        try
        {
            int Num(string key, int fallback) =>
                int.TryParse(_settingsIni?.Get("FEOptions", key)?.Trim(), out var v) ? v : fallback;
            DemoBox.IsChecked = Num("DemoGameControls", 1) != 0;
            ScrollDelaySlider.Value = Math.Clamp(Num("DemoScrollDelay", 1), 0, 5);
            DemoDurationSlider.Value = Math.Clamp(Num("DemoDuration", 5), 1, 60);
            ScrollDelayValue.Text = Seconds((int)ScrollDelaySlider.Value);
            DemoDurationValue.Text = Seconds((int)DemoDurationSlider.Value);
            bool enabled = _settingsIni != null;
            DemoBox.IsEnabled = ScrollDelaySlider.IsEnabled = DemoDurationSlider.IsEnabled = enabled;
        }
        finally { _fillingBrowse = false; }
    }

    void BrowseSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _fillingBrowse || _settingsIni == null) return;
        _animDirty = true;
        RefreshAnimState();
    }

    void BrowseSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ScrollDelayValue == null || DemoDurationValue == null) return; // still building the window
        ScrollDelayValue.Text = Seconds((int)ScrollDelaySlider.Value);
        DemoDurationValue.Text = Seconds((int)DemoDurationSlider.Value);
        BrowseSetting_Changed(sender, e);
    }

    void LoadAnimations()
    {
        StopPreview();
        _settingsIni = null;
        var path = SettingsIniPath;
        try
        {
            if (path.Length > 0 && File.Exists(path)) _settingsIni = IniFile.Load(path);
        }
        catch (Exception ex)
        {
            SetStatus(AnimSaveStatus, "Settings.ini couldn't be read: " + ex.Message, Bad);
        }

        _anims = LedBlinkyFolder.Length == 0 ? new List<AnimVm>() : AnimationFiles.List(LedBlinkyFolder).Select(f => new AnimVm
        {
            Path = f,
            Value = AnimationFiles.SettingValue(f),
            Folder = "",
        }).ToList();
        AnimationsSource.Text = _anims.Count > 0
            ? $"{_anims.Count} in {Path.Combine(LedBlinkyFolder, LedBlinkySettings.AnimationsFolder)}"
            : "No animations found in your LEDBlinky folder's lwa folder.";
        ApplyAnimFilter();

        var selectedKey = (EventsList.SelectedItem as EventVm)?.Event.Key;
        _events = LedBlinkySettings.Events.Select(ev => new EventVm
        {
            Event = ev,
            Value = _settingsIni?.Get(ev.Section, ev.Key)?.Trim() ?? "",
        }).ToList();
        EventsList.ItemsSource = _events;
        EventsList.SelectedItem = _events.FirstOrDefault(e => e.Event.Key == selectedKey) ?? _events.FirstOrDefault();


        if (_settingsIni == null)
            SetStatus(AnimSaveStatus, "Settings.ini not found in your LEDBlinky folder. Run LEDBlinky's configuration once to create it.", Warn);
        LoadBrowseSettings();
        RefreshAnimState();
    }

    void ApplyAnimFilter()
    {
        var q = AnimSearchBox.Text.Trim();
        AnimationsList.ItemsSource = q.Length == 0 ? _anims : _anims.Where(a => a.Value.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    void AnimSearch_TextChanged(object sender, TextChangedEventArgs e) { if (!_loading) ApplyAnimFilter(); }

    void EventsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EventsList.SelectedItem is not EventVm ev) return;
        AssignLabel.Text = "Use it for: " + ev.Title;
        AssignButton.Content = "Use for \u201c" + ev.Title.ToLowerInvariant() + "\u201d";
        // Show what this moment plays now.
        var file = AnimationFiles.Resolve(LedBlinkyFolder, ev.Value);
        var match = file == null ? null : _anims.FirstOrDefault(a => string.Equals(a.Path, file, StringComparison.OrdinalIgnoreCase));
        if (match != null) { AnimationsList.SelectedItem = match; AnimationsList.ScrollIntoView(match); }
        else if (ev.Value.Length > 0 && file == null)
        {
            AnimationsList.SelectedItem = null;
            AnimTitle.Text = ev.Value;
            AnimInfo.Text = "This file isn't in your LEDBlinky folder.";
        }
        RefreshAnimState();
    }

    void AnimationsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        StopPreview();
        _previewAnim = null;
        if (AnimationsList.SelectedItem is not AnimVm a) { RefreshAnimState(); return; }
        AnimTitle.Text = a.Name;
        try
        {
            if (a.Path.EndsWith(".lwa", StringComparison.OrdinalIgnoreCase))
            {
                AnimInfo.Text = "An older .lwa animation: it can be chosen, but not previewed here.";
            }
            else
            {
                _previewAnim = LwaxAnimation.Load(a.Path);
                var ports = _ports.Select(p => p.Row).ToList();
                bool fits = _previewAnim.Fits(ports);
                AnimInfo.Text = $"{_previewAnim.Frames.Count} frames, {_previewAnim.TotalMs / 1000.0:0.#} seconds. " +
                                (fits ? "Made for your LED controller." :
                                 ports.Count == 0 ? "Your wiring isn't loaded, so it can't be previewed." :
                                 "Made for a different LED controller (" + string.Join(", ", _previewAnim.Controllers) + "), so it won't light your buttons.");
                if (fits) StartPreview();
                else ShowPreviewFrame(-1);
            }
        }
        catch (Exception ex)
        {
            AnimInfo.Text = "Couldn't read this animation: " + ex.Message;
        }
        RefreshAnimState();
    }

    /// <summary>The preview picture: same layout as the Games tab, one LED per button of the cabinet.</summary>
    void BuildPreviewPanel()
    {
        LedVm Led(CabControl c, string label, double size) => new() { Label = label, WireLabel = c.LedLabel, Size = size, Brush = OffBrush };
        var players = _cabinet.Players.Select(p => new PreviewPlayerVm
        {
            Title = "PLAYER " + p.Number,
            StartCoin = new[] { p.Start, p.Coin }.OfType<CabControl>().Select(c => Led(c, c.Label, 30)).ToList(),
            Buttons = BottomUp(p.Buttons.Select(b => Led(b, b.Label, 42)).ToList(), ColumnsFor(p.Buttons.Count),
                () => new LedVm { Size = 42, Shown = Visibility.Hidden }),
            Columns = ColumnsFor(p.Buttons.Count),
        }).ToList();
        var menu = _cabinet.SystemButtons.Select(b => Led(b, b.Label.ToUpperInvariant(), 30)).ToList();
        PreviewPlayers.Tag = players.Count <= 1 ? 1 : 2;
        PreviewPlayers.ItemsSource = players;
        PreviewMenu.ItemsSource = menu;
        PreviewMenuStrip.Visibility = menu.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _previewLeds = players.SelectMany(p => p.StartCoin.Concat(p.Buttons)).Concat(menu).ToList();
    }

    void ShowPreviewFrame(int frame)
    {
        var colours = _previewAnim == null || frame < 0
            ? new Dictionary<string, (int R, int G, int B)>()
            : _previewAnim.ButtonColours(frame, _ports.Select(p => p.Row));
        foreach (var led in _previewLeds)
        {
            if (colours.TryGetValue(led.WireLabel, out var c) && (c.R > 0 || c.G > 0 || c.B > 0))
                led.Brush = BrushFor($"{c.R},{c.G},{c.B}");
            else led.Brush = OffBrush;
        }
    }

    void StartPreview()
    {
        if (_previewAnim == null || _previewAnim.Frames.Count == 0) return;
        _previewFrame = 0;
        ShowPreviewFrame(0);
        _animTimer.Interval = TimeSpan.FromMilliseconds(_previewAnim.Frames[0].DurationMs);
        _animTimer.Start();
        PlayButton.Content = "Stop";
    }

    void StopPreview()
    {
        _animTimer.Stop();
        PlayButton.Content = "Play";
    }

    void NextPreviewFrame()
    {
        if (_previewAnim == null || _previewAnim.Frames.Count == 0) { StopPreview(); return; }
        _previewFrame = (_previewFrame + 1) % _previewAnim.Frames.Count;
        ShowPreviewFrame(_previewFrame);
        _animTimer.Interval = TimeSpan.FromMilliseconds(_previewAnim.Frames[_previewFrame].DurationMs);
    }

    void PlayAnim_Click(object sender, RoutedEventArgs e)
    {
        if (_animTimer.IsEnabled) StopPreview();
        else StartPreview();
    }

    void AssignAnim_Click(object sender, RoutedEventArgs e)
    {
        if (EventsList.SelectedItem is not EventVm ev || AnimationsList.SelectedItem is not AnimVm a) return;
        ev.Value = a.Value;
        _animDirty = true;
        RefreshAnimState();
        Footer($"{ev.Title}: {a.Name}. Save to LEDBlinky to keep it.");
    }

    void ClearAnim_Click(object sender, RoutedEventArgs e)
    {
        if (EventsList.SelectedItem is not EventVm ev) return;
        ev.Value = "";
        _animDirty = true;
        RefreshAnimState();
        Footer($"{ev.Title}: no animation. Save to LEDBlinky to keep it.");
    }

    void RefreshAnimState()
    {
        bool haveIni = _settingsIni != null;
        PlayButton.IsEnabled = _previewAnim != null && _previewAnim.Frames.Count > 0;
        AssignButton.IsEnabled = haveIni && EventsList.SelectedItem is EventVm && AnimationsList.SelectedItem is AnimVm;
        ClearAnimButton.IsEnabled = haveIni && EventsList.SelectedItem is EventVm { Value.Length: > 0 };
        SaveAnimButton.IsEnabled = haveIni && _animDirty;
        DiscardAnimButton.IsEnabled = _animDirty;
        if (haveIni)
            SetStatus(AnimSaveStatus, _animDirty ? "You have unsaved animation choices." : "\u2713  Matches LEDBlinky's Settings.ini.",
                _animDirty ? Warn : Good);
    }

    bool SaveAnimNow()
    {
        if (_settingsIni == null) return false;
        try
        {
            foreach (var ev in _events) _settingsIni.Set(ev.Event.Section, ev.Event.Key, ev.Value);
            _settingsIni.Set("FEOptions", "DemoGameControls", DemoBox.IsChecked == true ? "1" : "0");
            _settingsIni.Set("FEOptions", "DemoScrollDelay", ((int)ScrollDelaySlider.Value).ToString());
            _settingsIni.Set("FEOptions", "DemoDuration", ((int)DemoDurationSlider.Value).ToString());
            var backup = _settingsIni.Save(SettingsIniPath, AppSettings.BackupDir);
            _animDirty = false;
            RefreshAnimState();
            Footer("Animations saved" + (backup != null ? ". The previous Settings.ini is in the backups folder." : ".") +
                   " Restart LEDBlinky or your front end to use them.");
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Couldn't save Settings.ini:\n\n" + ex.Message + "\n\nIf LEDBlinky's own configuration is open, close it and try again.",
                AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    void SaveAnim_Click(object sender, RoutedEventArgs e) => SaveAnimNow();

    void DiscardAnim_Click(object sender, RoutedEventArgs e)
    {
        if (!_animDirty) return;
        if (MessageBox.Show("Throw away the animation choices you haven't saved?", AppTitle,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _animDirty = false;
        LoadAnimations();
        Footer("Animation changes discarded");
    }

    // ------------------------------------------------------------------ the real buttons (through LEDBlinky.exe)

    bool _cabinetAnimPlaying;

    /// <summary>Runs LEDBlinky.exe with one of its documented commands, so the real buttons show something.</summary>
    bool RunLedBlinky(string args, string what)
    {
        var exe = Path.Combine(LedBlinkyFolder, "LEDBlinky.exe");
        if (args.Length == 0) return false;
        if (!File.Exists(exe))
        {
            Info("LEDBlinky.exe wasn't found in your LEDBlinky folder (Setup tab), so nothing can be shown on the cabinet from here.");
            return false;
        }
        try
        {
            Process.Start(new ProcessStartInfo(exe, args)
            {
                WorkingDirectory = LedBlinkyFolder,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            Footer(what);
            return true;
        }
        catch (Exception ex)
        {
            Info("Couldn't run LEDBlinky.exe:\n" + ex.Message);
            return false;
        }
    }

    (int R, int G, int B) Rgb(string? colour)
    {
        if (string.IsNullOrWhiteSpace(colour)) return (0, 0, 0);
        var c = _palette.Find(colour);
        if (c != null) return (c.R, c.G, c.B);
        var parts = colour.Split(',');
        if (parts.Length == 3 && parts.All(x => int.TryParse(x.Trim(), out _)))
            return (int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]));
        if (int.TryParse(colour, out var level)) return (level, level, level);
        return (0, 0, 0);
    }

    void ShowGameOnCabinet_Click(object sender, RoutedEventArgs e)
    {
        var first = Selected.FirstOrDefault();
        if (first == null || _system == null) return;
        var colours = Effective(first, out _, out _);
        var leds = _cabinet.All.ToDictionary(c => c.LedLabel,
            c => colours.TryGetValue(c.Control, out var v) ? Rgb(v) : (0, 0, 0), StringComparer.OrdinalIgnoreCase);
        RunLedBlinky(LedBlinkyCommands.SetButtons(leds, _ports.Select(p => p.Row)),
            $"Showing {(first.IsDefault ? "the default" : first.DisplayName)} on the cabinet (as painted here, saved or not).");
    }

    void TestGameOnCabinet_Click(object sender, RoutedEventArgs e)
    {
        var first = Selected.FirstOrDefault(g => !g.IsDefault);
        if (first == null || _system == null) { Info("Pick a game first."); return; }
        if (_dirty) Info("LEDBlinky lights what's saved: save first to see your latest changes.");
        RunLedBlinky(LedBlinkyCommands.LightGame(first.Rom, _system.SentAs),
            $"LEDBlinky is lighting {first.DisplayName} the way it will when the game starts.");
    }

    void CabinetAnim_Click(object sender, RoutedEventArgs e)
    {
        if (_cabinetAnimPlaying)
        {
            RunLedBlinky(LedBlinkyCommands.StopAnimation, "Stopped the animation on the cabinet.");
            _cabinetAnimPlaying = false;
            CabinetAnimButton.Content = "Play on the cabinet";
            return;
        }
        if (AnimationsList.SelectedItem is not AnimVm a) return;
        if (RunLedBlinky(LedBlinkyCommands.PlayAnimation(a.Path), $"Playing {a.Name} on the cabinet."))
        {
            _cabinetAnimPlaying = true;
            CabinetAnimButton.Content = "Stop on the cabinet";
        }
    }

    void LightPorts_Click(object sender, RoutedEventArgs e)
    {
        var selected = PortsGrid.SelectedItems.OfType<PortVm>().Select(p => p.Row).ToList();
        if (selected.Count == 0) { Info("Select one or more ports in the list first."); return; }
        RunLedBlinky(LedBlinkyCommands.SetPorts(selected, LedColour.Max),
            $"Lit port{(selected.Count == 1 ? "" : "s")} {string.Join(", ", selected.Select(p => p.Number))} on the cabinet.");
    }

    void AllPortsOff_Click(object sender, RoutedEventArgs e)
    {
        RunLedBlinky(LedBlinkyCommands.SetPorts(_ports.Select(p => p.Row), 0), "All LEDs off.");
    }

    // ------------------------------------------------------------------ wiring tab

    string InputMapPath => LedBlinkyFolder.Length == 0 ? "" : Path.Combine(LedBlinkyFolder, Cabinet.FileName);

    void LoadWiring()
    {
        StopCapture(null);
        _map = null;
        _ports = new List<PortVm>();
        var path = InputMapPath;
        if (path.Length == 0 || !File.Exists(path))
        {
            WiringSource.Text = "No LEDBlinkyInputMap.xml in your LEDBlinky folder yet. Run LEDBlinky's configuration " +
                                "wizard once so it records your LED controller and its ports; then everything else can be set here.";
            ApplyPortFilter();
            RefreshWiringState();
            return;
        }
        try
        {
            _map = InputMapFile.Load(path);
            _ports = _map.Ports().Select(r => new PortVm(r)).ToList();
            foreach (var p in _ports) p.Edited += OnPortEdited;
            var controllers = _map.ControllerList.Select(c => c.Name.Length > 0 ? c.Name : "controller " + c.Id);
            WiringSource.Text = $"{_ports.Count} ports on {string.Join(", ", controllers)}. From {path}";
        }
        catch (Exception ex)
        {
            WiringSource.Text = "LEDBlinkyInputMap.xml couldn't be read: " + ex.Message;
        }
        ApplyPortFilter();
        RefreshWiringState();
    }

    void ApplyPortFilter()
    {
        IEnumerable<PortVm> list = _ports;
        if (ShowUnusedPortsBox.IsChecked != true) list = list.Where(p => p.Label.Length > 0);
        var q = PortSearchBox.Text.Trim();
        if (q.Length > 0)
            list = list.Where(p => p.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                   p.InputCodes.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                   p.Number.ToString() == q);
        PortsGrid.ItemsSource = list.ToList();
    }

    void ShowUnusedPorts_Changed(object sender, RoutedEventArgs e) { if (!_loading) ApplyPortFilter(); }
    void PortSearch_TextChanged(object sender, TextChangedEventArgs e) { if (!_loading) ApplyPortFilter(); }

    void PortsGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e) { /* PortVm reports its own edits */ }

    /// <summary>The ports of one RGB button share a label and input codes: an edit to one updates the others.</summary>
    void OnPortEdited(PortVm port, string what)
    {
        if (what == nameof(PortVm.InputCodes) && port.Label.Length > 0)
            foreach (var sib in _ports.Where(p => p != port && p.Label.Equals(port.Label, StringComparison.OrdinalIgnoreCase)))
                sib.SetQuietly(codes: port.InputCodes);

        if (what == nameof(PortVm.Label) && port.Label.Length > 0)
        {
            // Joining an existing button: take its input codes, unless this port already has some.
            var codes = _ports.Where(p => p != port && p.Label.Equals(port.Label, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.InputCodes).FirstOrDefault(c => c.Length > 0);
            if (codes != null && port.InputCodes.Length == 0) port.SetQuietly(codes: codes);
        }
        MarkWiringDirty();
    }

    void MarkWiringDirty()
    {
        _wiringDirty = true;
        RefreshWiringState();
    }

    void RefreshWiringState()
    {
        SaveWiringButton.IsEnabled = _wiringDirty && _map != null;
        DiscardWiringButton.IsEnabled = _wiringDirty;
        if (_map == null)
        {
            SetStatus(WiringProblems, "", Muted);
            return;
        }

        var rows = _ports.Select(p => p.Row).ToList();
        var problems = InputMapFile.Check(rows);
        var noCodes = rows.Where(r => r.Label.Length > 0 && r.InputCodes.Length == 0)
            .Select(r => r.Label).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int buttons = rows.Where(r => r.Label.Length > 0).Select(r => r.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        var text = $"{buttons} buttons on {rows.Count} ports.";
        if (noCodes.Count > 0) text += $"\n\nNo input codes yet (LEDBlinky can't light these in games): {string.Join(", ", noCodes)}.";
        if (problems.Count > 0) text += "\n\n" + string.Join("\n", problems.Select(p => "\u2022 " + p));
        if (_wiringDirty) text += "\n\nYou have unsaved wiring changes.";
        SetStatus(WiringProblems, (problems.Count == 0 && noCodes.Count == 0 ? "\u2713  " : "") + text,
            problems.Count > 0 ? Bad : noCodes.Count > 0 ? Warn : Good);
    }

    void CapturePort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PortVm port }) return;
        if (_capturing == port) { StopCapture("Cancelled."); return; }
        StopCapture(null);
        _capturing = port;
        port.CaptureText = "Press it now";
        _captureTimer.Start();
        Footer($"Press the cabinet button for {(port.Label.Length > 0 ? port.Label : "port " + port.Number)} now...");
    }

    void StopCapture(string? message)
    {
        _captureTimer.Stop();
        if (_capturing != null) _capturing.CaptureText = "Press...";
        _capturing = null;
        if (message != null) Footer(message);
    }

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturing == null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed) return;
        e.Handled = true; // the key belongs to the capture, not to whatever has focus

        var code = KeyNames.ToInputCode(key.ToString());
        var port = _capturing;
        if (code == null)
        {
            StopCapture($"That key ({key}) has no name LEDBlinky knows. Type the input code into the row instead.");
            return;
        }
        StopCapture(null);
        port.InputCodes = code; // also updates the button's other ports
        var others = _ports.Where(p => p != port && p.Label.Length > 0 && p.InputCodes.Equals(code, StringComparison.OrdinalIgnoreCase)
                                       && !p.Label.Equals(port.Label, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Label).Distinct().ToList();
        Footer($"{(port.Label.Length > 0 ? port.Label : "Port " + port.Number)} is now {code}." +
               (others.Count > 0 ? $" {string.Join(", ", others)} already uses that key." : ""));
    }

    void NameSelectedPorts_Click(object sender, RoutedEventArgs e)
    {
        var selected = PortsGrid.SelectedItems.OfType<PortVm>().OrderBy(p => p.Row.ControllerId).ThenBy(p => p.Number).ToList();
        var label = NewLabelBox.Text.Trim().ToUpperInvariant();
        if (selected.Count == 0) { Info("Select the button's ports in the list first (Ctrl or Shift click)."); return; }
        if (label.Length == 0) { Info("Type the button's label first, such as P1B1, P2START or EXIT."); return; }
        if (selected.Count != 1 && selected.Count != 3)
        {
            Info("Select three ports for an RGB button (red, green, blue in that order) or one for a single-colour LED.");
            return;
        }

        var codes = _ports.Where(p => !selected.Contains(p) && p.Label.Equals(label, StringComparison.OrdinalIgnoreCase))
                        .Select(p => p.InputCodes).FirstOrDefault(c => c.Length > 0)
                    ?? selected.Select(p => p.InputCodes).FirstOrDefault(c => c.Length > 0) ?? "";
        var types = selected.Count == 3 ? new[] { "R", "G", "B" } : new[] { "" };
        for (int i = 0; i < selected.Count; i++) selected[i].SetQuietly(label, types[i], codes);
        MarkWiringDirty();
        ApplyPortFilter();
        Footer($"Ports {string.Join(", ", selected.Select(p => p.Number))} are now {label}." +
               (codes.Length == 0 ? " Press... on one of them to give it its input code." : ""));
    }

    void ClearSelectedPorts_Click(object sender, RoutedEventArgs e)
    {
        var selected = PortsGrid.SelectedItems.OfType<PortVm>().ToList();
        if (selected.Count == 0) return;
        foreach (var p in selected) p.SetQuietly("", "", "");
        MarkWiringDirty();
        ApplyPortFilter();
        Footer($"{selected.Count} port(s) marked as unused.");
    }

    bool SaveWiringNow()
    {
        if (_map == null) return false;
        PortsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var problems = InputMapFile.Check(_ports.Select(p => p.Row));
        if (problems.Count > 0 && MessageBox.Show(
                "The wiring has problems:\n\n" + string.Join("\n", problems) + "\n\nSave anyway?",
                AppTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
        try
        {
            _map.Apply(_ports.Select(p => p.Row));
            var backup = _map.Save(InputMapPath, AppSettings.BackupDir);
            _wiringDirty = false;
            LoadEverything(keepSystem: true); // the cabinet picture and input codes follow the new wiring
            Footer("Wiring saved" + (backup != null ? ". The previous version is in the backups folder." : ".") +
                   " Restart LEDBlinky or your front end so it reads it.");
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Couldn't save LEDBlinkyInputMap.xml:\n\n" + ex.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    void SaveWiring_Click(object sender, RoutedEventArgs e) => SaveWiringNow();

    void DiscardWiring_Click(object sender, RoutedEventArgs e)
    {
        if (!_wiringDirty) return;
        if (MessageBox.Show("Throw away the wiring changes you haven't saved?", AppTitle,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _wiringDirty = false;
        LoadWiring();
        Footer("Wiring changes discarded");
    }

    // ------------------------------------------------------------------ setup tab

    void PathBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        _pathTimer.Stop();
        _pathTimer.Start();
        if (_dirty && ReferenceEquals(sender, LedBlinkyBox))
            Footer("You have unsaved changes: save or discard them before switching LEDBlinky folders.");
    }

    void BrowseLedBlinky_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select your LEDBlinky folder" };
        if (dialog.ShowDialog() == true) LedBlinkyBox.Text = dialog.FolderName;
    }

    void DetectLedBlinky_Click(object sender, RoutedEventArgs e)
    {
        var found = Detector.FindLedBlinky();
        if (found != null) LedBlinkyBox.Text = found;
        else Info("Couldn't find LEDBlinky in the usual places. Press Browse and pick its folder yourself.");
    }

    void BrowseRetroBat_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select your RetroBat folder" };
        if (dialog.ShowDialog() == true) RetroBatBox.Text = dialog.FolderName;
    }

    void DetectRetroBat_Click(object sender, RoutedEventArgs e)
    {
        var found = Detector.FindRetroBat();
        if (found != null) RetroBatBox.Text = found;
        else Info("Couldn't find RetroBat in the usual places. Press Browse and pick the folder yourself.");
    }

    void BrowseRoms_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select your roms folder" };
        if (dialog.ShowDialog() == true) RomsBox.Text = dialog.FolderName;
    }

    void MameBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        BuildSystems(_system?.Title);
    }

    void OpenBackups_Click(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(AppSettings.BackupDir); } catch { /* opening will report the problem */ }
        OpenShell(AppSettings.BackupDir);
    }

    void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (_dirty && MessageBox.Show("Reloading throws away the changes you haven't saved. Carry on?", AppTitle,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _dirty = false;
        LoadEverything(keepSystem: true);
        Footer("Reloaded from disk");
    }

    // ------------------------------------------------------------------ colours tab

    void Channel_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RedLabel == null || GreenLabel == null || BlueLabel == null || NewColourPreview == null) return;
        int r = (int)RedSlider.Value, g = (int)GreenSlider.Value, b = (int)BlueSlider.Value;
        RedLabel.Text = "Red " + r;
        GreenLabel.Text = "Green " + g;
        BlueLabel.Text = "Blue " + b;
        var (sr, sg, sb) = new LedColour("x", r, g, b).ToScreen();
        NewColourPreview.Background = new SolidColorBrush(Color.FromRgb(sr, sg, sb));
    }

    void AddColour_Click(object sender, RoutedEventArgs e)
    {
        var name = NewColourName.Text.Trim();
        var problem = ColourPalette.ValidateNewName(name, _palette);
        if (problem != null)
        {
            SetStatus(AddColourStatus, "\u2717  " + problem, Bad);
            return;
        }
        if (!Directory.Exists(LedBlinkyFolder))
        {
            SetStatus(AddColourStatus, "\u2717  Choose your LEDBlinky folder on the Setup tab first.", Bad);
            return;
        }

        try
        {
            var colour = new LedColour(name, (int)RedSlider.Value, (int)GreenSlider.Value, (int)BlueSlider.Value);
            if (!_palette.FromFile && !File.Exists(PalettePath))
            {
                // No Color-RGB.ini yet: start one with the usual names so they keep working.
                foreach (var c in _palette.Colours) ColourPalette.AppendToFile(PalettePath, c, AppSettings.BackupDir);
            }
            ColourPalette.AppendToFile(PalettePath, colour, AppSettings.BackupDir);
            _palette = ColourPalette.Load(PalettePath);
            _currentColour = name;
            RefreshPalette();
            RefreshSetupStatus();
            ShowEditor();
            NewColourName.Text = "";
            SetStatus(AddColourStatus, $"\u2713  Added {name}. It's selected on the Games tab, ready to paint with.", Good);
        }
        catch (Exception ex)
        {
            SetStatus(AddColourStatus, "\u2717  Couldn't add it: " + ex.Message, Bad);
        }
    }

    // ------------------------------------------------------------------ updates

    UpdateInfo? _update;

    async System.Threading.Tasks.Task CheckForUpdatesAsync(bool userAsked)
    {
        CheckUpdatesButton.IsEnabled = false;
        if (userAsked) SetStatus(UpdateStatus, "Checking...", Muted);
        var (update, problem) = await UpdateCheck.CheckAsync(AppInfo.Version);
        CheckUpdatesButton.IsEnabled = true;

        if (update != null)
        {
            _update = update;
            SetStatus(UpdateStatus, $"Version {update.Version} is available (you have {AppInfo.Version}).", Warn);
            // Unasked, a version the user chose to skip isn't pushed at them again.
            if (userAsked || !string.Equals(_settings.SkippedVersion, update.Version, StringComparison.OrdinalIgnoreCase))
            {
                UpdateButton.Content = $"Update to {update.Version}";
                UpdateButton.Visibility = Visibility.Visible;
                Footer($"BatLedColours {update.Version} is available. Press Update in the top right to download it.");
            }
        }
        else if (problem != null)
        {
            if (userAsked) SetStatus(UpdateStatus, problem, Muted);
        }
        else
        {
            SetStatus(UpdateStatus, $"\u2713  You have the newest version ({AppInfo.Version}).", Good);
        }
    }

    void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_update == null) return;
        var notes = _update.Notes.Trim();
        if (notes.Length > 600) notes = notes[..600] + "...";
        var answer = MessageBox.Show(
            $"BatLedColours {_update.Version} is available (you have {AppInfo.Version})." +
            (notes.Length > 0 ? "\n\nWhat's new:\n" + notes : "") +
            "\n\nOpen the download page now? Choose No to skip this version.",
            AppTitle, MessageBoxButton.YesNoCancel, MessageBoxImage.Information);
        if (answer == MessageBoxResult.Yes) OpenShell(_update.Url);
        else if (answer == MessageBoxResult.No)
        {
            _settings.SkippedVersion = _update.Version;
            _settings.Save();
            UpdateButton.Visibility = Visibility.Collapsed;
            Footer($"Version {_update.Version} skipped. Check for updates on the About tab any time.");
        }
    }

    async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync(userAsked: true);

    void AutoUpdate_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.CheckForUpdates = AutoUpdateBox.IsChecked == true;
        _settings.Save();
    }

    // ------------------------------------------------------------------ about tab and helpers

    void InitAbout()
    {
        AboutName.Text = AppInfo.Name;
        AboutVersion.Text = "Version " + AppInfo.VersionWithStage;
        StageBadgeText.Text = AppInfo.Stage.ToUpperInvariant();
        StageBadge.Visibility = AppInfo.Stage.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AboutMadeBy.Text = $"Made in {AppInfo.YearMade} by {AppInfo.Author}";
        AboutDescription.Text = AppInfo.Description;
        AboutVersionValue.Text = AppInfo.VersionWithStage + (AppInfo.Stage.Length > 0 ? " (a test version: please report problems)" : "");
        AboutYearValue.Text = AppInfo.YearMade.ToString();
        AboutAuthorValue.Text = AppInfo.Author;
        AboutFolderValue.Text = AppSettings.Dir;
        AboutGitHubButton.Tag = AppInfo.RepositoryUrl;
        AboutWebsiteButton.Tag = AppInfo.WebsiteUrl;
        AboutIssuesButton.Tag = AppInfo.IssuesUrl;
        AboutSisterButton.Tag = AppInfo.SisterAppUrl;
        FooterVersion.Text = $"{AppInfo.Name} {AppInfo.VersionWithStage}  \u00b7  {AppInfo.Copyright}";
        FooterText.Text = "Pick a system, pick games, pick a colour, click buttons, then Save to LEDBlinky.";
    }

    void Footer(string text) => FooterText.Text = text;

    static void Info(string text) =>
        MessageBox.Show(text, AppTitle, MessageBoxButton.OK, MessageBoxImage.Information);

    static void OpenShell(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Info("Couldn't open " + path + ":\n" + ex.Message); }
    }

    void OpenLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url }) OpenShell(url);
    }

    void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(AppSettings.Dir); } catch { /* opening will report the problem */ }
        OpenShell(AppSettings.Dir);
    }
}
