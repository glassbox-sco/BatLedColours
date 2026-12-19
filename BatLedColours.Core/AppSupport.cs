using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace BatLedColours.Core;

/// <summary>Name, author and version shown on the About tab.</summary>
public static class AppInfo
{
    public const string Name = "BatLedColours";
    public const string Author = "Calum Roberts and Claude (Anthropic)";
    public const int YearMade = 2026;

    /// <summary>Shown as a badge in the window and after the version number. Set to "" for a full release.</summary>
    public const string Stage = "Beta";

    public static string VersionWithStage => Stage.Length == 0 ? Version : Version + " " + Stage.ToLowerInvariant();
    public const string Description =
        "BatLedColours sets the arcade button colours for every game an emulator runs, and saves them into " +
        "LEDBlinkyControls.xml, the file LEDBlinky reads when a game starts. It is the colour companion to " +
        "BatLedBlinky, which tells LEDBlinky which game RetroBat is starting.";

    public const string RepositoryUrl = "https://github.com/glassbox-sco/BatLedColours";
    public const string WebsiteUrl = "https://glassbox-sco.github.io/BatLedColours/";
    public const string SisterAppUrl = "https://github.com/glassbox-sco/BatLedBlinky";
    public static string IssuesUrl => RepositoryUrl + "/issues";
    public static string ReleasesUrl => RepositoryUrl + "/releases/latest";

    /// <summary>GitHub's public API for this repository's newest release (no sign-in needed).</summary>
    public const string LatestReleaseApi = "https://api.github.com/repos/glassbox-sco/BatLedColours/releases/latest";

    public static string Copyright => "\u00a9 " + YearMade + " " + Author;

    public static string GetVersion(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info)) return info.Split('+')[0];
        var v = assembly.GetName().Version;
        return v == null ? "unknown" : $"{v.Major}.{v.Minor}.{v.Build}";
    }

    public static string Version => GetVersion(Assembly.GetEntryAssembly() ?? typeof(AppInfo).Assembly);
}

/// <summary>The app's remembered choices.</summary>
public sealed class AppSettings
{
    public string RetroBatPath { get; set; } = "";
    public string LedBlinkyFolder { get; set; } = "";
    public string RomsFolder { get; set; } = "";
    public bool MameGamesUnderMame { get; set; } = true;
    public bool CheckForUpdates { get; set; } = true;
    public string SkippedVersion { get; set; } = "";
    public string LastSystem { get; set; } = "";
    public List<string> RecentColours { get; set; } = new();
    public CabinetSpec Cabinet { get; set; } = new();

    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BatLedColours");

    public static string FilePath => Path.Combine(Dir, "settings.json");
    public static string BackupDir => Path.Combine(Dir, "backups");

    public static AppSettings Load(string? path = null)
    {
        try
        {
            path ??= FilePath;
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
        }
        catch { /* a broken settings file just means "start fresh" */ }
        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        try
        {
            path ??= FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* not being able to remember a path must never crash the app */ }
    }
}

/// <summary>Looks in the usual places for RetroBat and LEDBlinky.</summary>
public static class Detector
{
    static IEnumerable<string> Roots()
    {
        var list = new List<string>();
        foreach (var drive in new[] { "C", "D", "E", "F" }) list.Add(drive + @":\");
        list.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        list.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        list.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        list.Add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        return list.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    public static bool LooksLikeRetroBat(string? path)
    {
        try { return !string.IsNullOrWhiteSpace(path) && Directory.Exists(Path.Combine(path, "emulationstation")); }
        catch { return false; }
    }

    public static bool LooksLikeLedBlinky(string? folder)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(folder) &&
                   (File.Exists(Path.Combine(folder, "LEDBlinky.exe")) ||
                    File.Exists(Path.Combine(folder, ControlsFile.FileName)));
        }
        catch { return false; }
    }

    /// <summary>Accepts the LEDBlinky folder, LEDBlinky.exe or the controls file, and returns the folder.</summary>
    public static string ResolveLedBlinkyFolder(string? input)
    {
        var text = (input ?? "").Trim().Trim('"');
        if (text.Length == 0) return "";
        try
        {
            if (File.Exists(text)) return Path.GetDirectoryName(text) ?? text;
        }
        catch { /* fall through */ }
        return text;
    }

    public static string? FindRetroBat()
    {
        foreach (var root in Roots())
        {
            try
            {
                var candidate = Path.Combine(root, "RetroBat");
                if (LooksLikeRetroBat(candidate)) return candidate;
            }
            catch { /* unreadable drive: skip */ }
        }
        return null;
    }

    public static string? FindLedBlinky()
    {
        foreach (var root in Roots())
        {
            try
            {
                var candidate = Path.Combine(root, "LEDBlinky");
                if (LooksLikeLedBlinky(candidate)) return candidate;
            }
            catch { /* unreadable drive: skip */ }
        }
        return null;
    }
}
