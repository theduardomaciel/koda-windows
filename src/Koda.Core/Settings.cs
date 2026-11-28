using System.Text.Json;
using System.Text.Json.Serialization;

namespace Koda.Core;

/// <summary>How the app looks: the system's, or the listener's.</summary>
public enum Theme
{
    System,
    Light,
    Dark,
}

/// <summary>How much of the songs kept from listening may take; downloads don't count.</summary>
public enum CacheLimit : long
{
    Small = 500_000_000,
    Standard = 1_000_000_000,
    Large = 2_000_000_000,
    Huge = 5_000_000_000,
}

/// <summary>How the saved collections are ordered.</summary>
public enum LibrarySort
{
    Recent,
    Title,
    Artist,
}

/// <summary>How Liked Songs and the Songs page are ordered.</summary>
public enum SongSort
{
    Recent,
    Title,
    TitleDescending,
    Artist,
    MostPlayed,
}

/// <summary>
/// What the listener has chosen, each saved the moment it changes.
///
/// The same choices the Mac app makes, with the same names and the same defaults:
/// the theme, the drifting player colours, the lyrics services and how they behave,
/// what is remembered, and how much is kept on disk. The Windows-only ones (closing to
/// the tray, Koda's own volume) live here too.
///
/// The settings belong to the engine, not to the shell: the engine reads them - the
/// lyrics services, the cache limit, the history - and the shell writes them.
/// </summary>
/// <summary>The named looks the lyrics panel offers; Custom means a knob was moved by hand.</summary>
public enum LyricsPreset
{
    Koda,
    Expressive,
    Minimal,
    Custom,
}

/// <summary>How the sung words light: the sweep, a heavier Expressive line, or plain classic lines.</summary>
public enum LyricsRenderer
{
    Sweep,
    Expressive,
    Classic,
}

/// <summary>How backing vocals are drawn: as they came, without their brackets, or not at all.</summary>
public enum BackingVocalsMode
{
    Shown,
    WithoutParentheses,
    Hidden,
}

public sealed class Settings
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter<Theme>(),
            new JsonStringEnumConverter<CacheLimit>(),
            new JsonStringEnumConverter<LyricsSource>(),
            new JsonStringEnumConverter<LyricsPreset>(),
            new JsonStringEnumConverter<LyricsRenderer>(),
            new JsonStringEnumConverter<BackingVocalsMode>(),
            new JsonStringEnumConverter<LibrarySort>(),
            new JsonStringEnumConverter<SongSort>(),
        },
    };

    private static Settings? _current;

    /// <summary>The settings of this install.</summary>
    public static Settings Current => _current ??= Load();

    /// <summary>Where the settings live.</summary>
    public static string Path => System.IO.Path.Combine(DataPaths.Root, "settings.json");

    /// <summary>How the app looks.</summary>
    public Theme Theme { get; set; } = Theme.System;

    /// <summary>The cover's colours drift behind Now Playing; off, they hold still.</summary>
    public bool AnimatesPlayerBackground { get; set; } = true;

    /// <summary>The services lyrics can come from, in the order they are asked.</summary>
    public static readonly LyricsSource[] DefaultLyricsSources =
    [
        LyricsSource.BetterLyrics, LyricsSource.Unison, LyricsSource.SpicyLyrics,
        LyricsSource.BiniLyrics, LyricsSource.YouLyPlus, LyricsSource.BetterLyricsQQ,
        LyricsSource.NetEase, LyricsSource.SimpMusic, LyricsSource.Lrclib,
        LyricsSource.BetterLyricsKugou, LyricsSource.KuGou,
    ];

    /// <summary>The source order's revision. A newer release moves the recommended
    /// providers to the top once; after that, a drag is the listener's own order.</summary>
    public const int CurrentLyricsSourceOrderVersion = 2;

    /// <summary>Which revision of the recommended order the file was saved with.</summary>
    public int LyricsSourceOrderVersion { get; set; }

    /// <summary>Every lyrics service, best first; the finest timing wins and this order breaks a tie.</summary>
    public List<LyricsSource> LyricsSourceOrder { get; set; } = [.. DefaultLyricsSources];

    /// <summary>The services the listener turned off.</summary>
    public List<LyricsSource> DisabledLyricsSources { get; set; } = [];

    /// <summary>Words rise as they start and held notes swell.</summary>
    public bool LyricsMotion { get; set; } = true;

    /// <summary>The named look the lyrics panel asks for; moving a knob makes it Custom.</summary>
    public LyricsPreset LyricsPreset { get; set; } = LyricsPreset.Koda;

    /// <summary>How the words light: the sweep, the heavier Expressive look, or classic lines.</summary>
    public LyricsRenderer LyricsRenderer { get; set; } = LyricsRenderer.Sweep;

    /// <summary>Keep the visual gap between words proportional to their scale. Off, a
    /// scaled word stays in its layout slot and never pushes its neighbours.</summary>
    public bool LyricsCompensateSpacing { get; set; }

    /// <summary>The height of a line, as a multiplier on the theme's 1.35.</summary>
    public double LyricsLineSpacing
    {
        get => _lyricsLineSpacing;
        set => _lyricsLineSpacing = Math.Clamp(value, 0.85, 1.5);
    }

    private double _lyricsLineSpacing = 1.0;

    /// <summary>The blank space between lyric lines, in effective pixels (top and bottom
    /// together). Separate from the line's own height: this is the gap between lines.</summary>
    public double LyricsLineGap
    {
        get => _lyricsLineGap;
        set => _lyricsLineGap = Math.Clamp(value, 0, 64);
    }

    private double _lyricsLineGap = 32;

    /// <summary>How strongly the lines other than the one being sung step back.</summary>
    public double LyricsIdleOpacity
    {
        get => _lyricsIdleOpacity;
        set => _lyricsIdleOpacity = Math.Clamp(Math.Round(value, 2), 0.05, 0.8);
    }

    private double _lyricsIdleOpacity = 0.15;

    /// <summary>How soft the front of the sung highlight is, 0 (a hard edge) to 1.</summary>
    public double LyricsSoftness
    {
        get => _lyricsSoftness;
        set => _lyricsSoftness = Math.Clamp(value, 0, 1);
    }

    private double _lyricsSoftness = 0.35;

    /// <summary>Show the sidebar hide/show button in the title bar. The pane's own toggle
    /// and Ctrl+B work without it; upstream shipped the button, so it stays optional.</summary>
    public bool ShowsTitleBarSidebarToggle { get; set; }

    /// <summary>How far a held note swells and glows, 0 to 2.</summary>
    public double LyricsGlowIntensity
    {
        get => _lyricsGlowIntensity;
        set => _lyricsGlowIntensity = Math.Clamp(value, 0, 2);
    }

    private double _lyricsGlowIntensity = 1.0;

    /// <summary>The lyric typeface; the panel falls back to its own if the family is absent.</summary>
    public string LyricsFont { get; set; } = "Segoe UI Variable Text";

    /// <summary>Applies a named look, size and line gap included. Call inside
    /// <see cref="Update"/> so it is saved once.</summary>
    public void ApplyLyricsPreset(LyricsPreset preset)
    {
        LyricsPreset = preset;
        switch (preset)
        {
            case LyricsPreset.Koda:
                LyricsRenderer = LyricsRenderer.Sweep;
                LyricsFontSize = 40;
                LyricsLineGap = 32;
                LyricsLineSpacing = 1.0;
                LyricsIdleOpacity = 0.15;
                LyricsSoftness = 0.35;
                LyricsGlowIntensity = 1.0;
                LyricsFont = "Segoe UI Variable Text";
                LyricsMotion = true;
                break;
            case LyricsPreset.Expressive:
                LyricsRenderer = LyricsRenderer.Expressive;
                LyricsFontSize = 44;
                LyricsLineGap = 36;
                LyricsLineSpacing = 0.90;
                LyricsIdleOpacity = 0.10;
                LyricsSoftness = 0.20;
                LyricsGlowIntensity = 1.0;
                LyricsFont = "Segoe UI Variable Display";
                LyricsMotion = true;
                break;
            case LyricsPreset.Minimal:
                LyricsRenderer = LyricsRenderer.Classic;
                LyricsFontSize = 32;
                LyricsLineGap = 40;
                LyricsLineSpacing = 0.95;
                LyricsIdleOpacity = 0.10;
                LyricsSoftness = 0.0;
                LyricsGlowIntensity = 0.0;
                LyricsFont = "Segoe UI";
                LyricsMotion = false;
                break;
            case LyricsPreset.Custom:
                break;
        }
    }

    /// <summary>The size of a sung line, in effective pixels; backing vocals follow at 70%.
    /// Kept between 16 and 64, the slider's ends.</summary>
    public double LyricsFontSize
    {
        get => _lyricsFontSize;
        set => _lyricsFontSize = Math.Clamp(value, 16, 64);
    }

    private double _lyricsFontSize = 40;

    /// <summary>The old three-step size, read once from an earlier settings file and never
    /// written: Small and Large keep their place either side of the default.</summary>
    [JsonPropertyName("lyricsSize")]
    public string? LegacyLyricsSize
    {
        get => null;
        set => _lyricsFontSize = value switch
        {
            "Small" => 32,
            "Large" => 48,
            _ => _lyricsFontSize,
        };
    }

    /// <summary>How backing vocals are drawn: as they came, without their brackets, or hidden.</summary>
    public BackingVocalsMode BackingVocals { get; set; } = BackingVocalsMode.Shown;

    /// <summary>Off, nothing played is added to history, Quick picks or stats.</summary>
    public bool SavesListeningHistory { get; set; } = true;

    /// <summary>Off, what is searched for is not remembered.</summary>
    public bool SavesSearchHistory { get; set; } = true;

    /// <summary>Off, the library stays on this PC: likes and saves aren't read from or sent to the account.</summary>
    public bool SyncsYouTubeLibrary { get; set; } = true;

    /// <summary>Off, plays aren't filed in the account's YouTube history.</summary>
    public bool SendsPlaysToYouTube { get; set; } = true;

    /// <summary>How much of the songs kept from listening may take.</summary>
    public CacheLimit CacheLimit { get; set; } = CacheLimit.Standard;

    /// <summary>When the queue ends, the radio of the last song keeps it going.</summary>
    public bool Autoplay { get; set; } = true;

    /// <summary>The tallest picture a video starts at, in lines (720, 1080…); 0 lets it follow
    /// the connection. 1080p unless chosen otherwise. A video offering less plays its best below it.</summary>
    public int VideoQuality
    {
        get => _videoQuality;
        set => _videoQuality = VideoQualities.Contains(value) ? value : 1080;
    }

    public static readonly int[] VideoQualities = [0, 2160, 1440, 1080, 720, 480, 360, 240, 144];

    private int _videoQuality = 1080;

    /// <summary>Videos in the sidebar. Off by default: Koda is a music app until the listener
    /// turns videos on in Settings.</summary>
    public bool ShowsVideos { get; set; }

    /// <summary>Last.fm in the sidebar. On by default; the Settings page can hide the shortcut
    /// without disconnecting the account or stopping scrobbles.</summary>
    public bool ShowsLastFm { get; set; } = true;

    /// <summary>At a video's end, the next in Up Next starts after a short countdown.</summary>
    public bool AutoplaysVideos { get; set; } = true;

    /// <summary>Experimental GPU frame interpolation for SDR video up to 1080p. Off by default.</summary>
    public bool SmoothMotion { get; set; }

    /// <summary>Interpolation's upper limit. The presenter also respects the current display.</summary>
    public int SmoothMotionMaxFps
    {
        get => _smoothMotionMaxFps;
        set => _smoothMotionMaxFps = value is 60 or 120 ? value : 120;
    }
    private int _smoothMotionMaxFps = 120;

    public bool ShowsVideoStats { get; set; }

    /// <summary>The watch page's theater layout: the video across the whole page on black, the
    /// details and Up Next under it; off, Up Next sits beside the video.</summary>
    public bool VideoTheater { get; set; }

    /// <summary>The sidebar hidden entirely, from the title bar's button or Ctrl+B; the pages
    /// take the whole width. Off by default.</summary>
    public bool HidesSidebar { get; set; }

    /// <summary>Opening Now Playing folds the sidebar to its icons, and leaving it unfolds
    /// the sidebar the listener had. Off by default: the sidebar stays as it was.</summary>
    public bool CollapsesSidebarOnNowPlaying { get; set; }

    /// <summary>The sidebar's Videos section open. The section reaches the pane only when
    /// <see cref="ShowsVideos"/> is on; its collapsed state is kept meanwhile.</summary>
    public bool VideosSectionExpanded { get; set; } = true;

    /// <summary>The sidebar's Library section open, showing its rows rather than one header.</summary>
    public bool LibrarySectionExpanded { get; set; } = true;

    /// <summary>The sidebar's Playlists section open, showing the playlist list.</summary>
    public bool PlaylistsSectionExpanded { get; set; } = true;

    /// <summary>Sponsor reads, self-promotion and subscribe reminders in videos are skipped,
    /// as SponsorBlock's community marked them. On by default.</summary>
    public bool SkipsSponsors { get; set; } = true;

    /// <summary>Buttons beside previous and next jump back or ahead within the song.</summary>
    public bool ShowsSkipButtons { get; set; } = true;

    /// <summary>The next song under the title in the player bar, and as a row in the sidebar.
    /// Off by default: the bar and the pane keep to what is playing until it is asked for.</summary>
    public bool ShowsNextSong { get; set; }

    /// <summary>How far those buttons jump. Only the four the settings offer are kept;
    /// anything else reads as ten seconds, the Mac's default.</summary>
    public int SkipSeconds
    {
        get => _skipSeconds;
        set => _skipSeconds = SkipIntervals.Contains(value) ? value : 10;
    }

    public static readonly int[] SkipIntervals = [5, 10, 15, 30];

    private int _skipSeconds = 10;

    /// <summary>Closing the window keeps Koda in the notification area, still playing.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Koda's own volume, under the system's.</summary>
    public double Volume { get; set; } = 100;

    /// <summary>Loud masters are brought down to YouTube's -14 LUFS target, so songs play at
    /// a similar volume. Quiet ones are left alone rather than boosted.</summary>
    public bool NormalizesVolume { get; set; } = true;

    /// <summary>Songs overlap as one ends and the next begins, the old fading out as the new
    /// fades in. Skips get a short fade too, so changing songs never cuts off mid-note.</summary>
    public bool Crossfades { get; set; } = true;

    /// <summary>How long songs overlap, in seconds; kept between 1 and 12, as on the Mac.</summary>
    public double CrossfadeSeconds
    {
        get => _crossfadeSeconds;
        set => _crossfadeSeconds = double.IsFinite(value) ? Math.Clamp(Math.Round(value), 1, 12) : 5;
    }

    private double _crossfadeSeconds = 5;

    /// <summary>The playing song on the listener's Discord profile, through the Discord app on this PC.</summary>
    public bool SharesOnDiscord { get; set; }

    /// <summary>A notification with the song while Koda is in the background.</summary>
    public bool ShowsSongNotifications { get; set; } = true;

    /// <summary>How saved albums, playlists and artists are ordered in the library.</summary>
    public LibrarySort LibrarySort { get; set; } = LibrarySort.Recent;

    /// <summary>How Liked Songs is ordered.</summary>
    public SongSort SongSort { get; set; } = SongSort.Recent;

    /// <summary>Koda starts with Windows, so the music is a click away after sign-in.</summary>
    public bool OpenAtLogin { get; set; }

    /// <summary>The last window position and size, in physical pixels: where the listener
    /// left Koda. Zero width or height means no placement has been saved yet.</summary>
    public int WindowLeft { get; set; }

    public int WindowTop { get; set; }

    public int WindowWidth { get; set; }

    public int WindowHeight { get; set; }

    /// <summary>The window was maximised when it was last closed.</summary>
    public bool WindowMaximized { get; set; }

    /// <summary>How much the window's content is scaled, as a browser's zoom: 1 is 100%.</summary>
    public double UiZoom { get; set; } = 1;

    /// <summary>Show global charts and trending songs on Home, even when they don't match your taste.</summary>
    public bool ShowsGlobalContent { get; set; } = true;

    /// <summary>The audio render device Koda plays through; null is the system default.</summary>
    public string? AudioDeviceId { get; set; }

    /// <summary>Download lossless FLAC from the listener's lossless server instead of YouTube streams.
    /// Only takes effect once <see cref="LosslessServerUrl"/> is set.</summary>
    public bool LosslessDownloads { get; set; }

    /// <summary>The lossless server's address, typed in by the listener; null until they do.</summary>
    public string? LosslessServerUrl { get; set; }

    /// <summary>The lossless server's signing secret, if it asks for one; null signs nothing.</summary>
    public string? LosslessServerSecret { get; set; }

    /// <summary>True when lossless downloads are on and there is a server to take them from.</summary>
    [JsonIgnore]
    public bool UsesLosslessServer => LosslessDownloads && !string.IsNullOrWhiteSpace(LosslessServerUrl);

    /// <summary>Raised when a setting changes, so what listens to it can follow.</summary>
    public event Action<Settings>? Changed;

    /// <summary>The services to ask, best first.</summary>
    [JsonIgnore]
    public IReadOnlyList<LyricsSource> LyricsSources =>
        LyricsSourceOrder.Where(s => !DisabledLyricsSources.Contains(s)).ToList();

    /// <summary>Whether a service is on.</summary>
    public bool IsEnabled(LyricsSource source) => !DisabledLyricsSources.Contains(source);

    /// <summary>Turns a service on or off. The last one cannot be turned off: the lyrics
    /// need somewhere to come from.</summary>
    public void SetEnabled(LyricsSource source, bool on)
    {
        if (on)
        {
            DisabledLyricsSources.Remove(source);
            return;
        }

        if (LyricsSources.Count > 1)
        {
            DisabledLyricsSources.Add(source);
        }
    }

    /// <summary>Replaces the priority order, keeping any service the new order forgot
    /// at the end so a drag can never lose a provider.</summary>
    public void SetLyricsSourceOrder(IEnumerable<LyricsSource> order)
    {
        var listed = order.Distinct().ToList();
        foreach (var source in LyricsSourceOrder)
        {
            if (!listed.Contains(source))
            {
                listed.Add(source);
            }
        }

        LyricsSourceOrder = listed;
    }

    /// <summary>Changes a setting and writes the file. A continuous control (a slider
    /// being dragged) can pass <paramref name="save"/> false: listeners still hear the
    /// change at once, and the page writes the final value when the movement settles.</summary>
    public void Update(Action<Settings> change, bool save = true)
    {
        change(this);
        if (save)
        {
            Save();
        }

        Changed?.Invoke(this);
    }

    /// <summary>Writes the settings to their file.</summary>
    public void Save()
    {
        try
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(Path, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception)
        {
            // Settings that cannot be written are settings that keep their defaults.
        }
    }

    /// <summary>Reads the settings, falling back to the defaults. The path is a parameter so
    /// a file can be read from somewhere else (the old shell-settings.json, or a test).</summary>
    public static Settings Load(string? path = null)
    {
        try
        {
            // The old name is only a fallback for the default path, not for a file asked for.
            var fallback = path is null;
            path ??= Path;
            if (!File.Exists(path) && fallback)
            {
                path = System.IO.Path.Combine(DataPaths.Root, "shell-settings.json");
            }

            if (!File.Exists(path))
            {
                return new Settings { LyricsSourceOrderVersion = CurrentLyricsSourceOrderVersion };
            }

            var text = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<Settings>(text, Options);
            if (settings is null)
            {
                return new Settings { LyricsSourceOrderVersion = CurrentLyricsSourceOrderVersion };
            }

            // A saved preset name is a request for the named look, so refresh it every
            // launch. That also lifts values left behind by an older default (the size
            // that used to be 20, for one). A file with no preset name predates the
            // named looks and keeps its own size; a Custom mix is left exactly as saved.
            if (HasSavedPreset(text) && settings.LyricsPreset != LyricsPreset.Custom)
            {
                settings.ApplyLyricsPreset(settings.LyricsPreset);
            }

            // A release that changes the recommended order puts the best providers at the
            // top once. After that, the listener's own drag order is what is kept.
            if (settings.LyricsSourceOrderVersion < CurrentLyricsSourceOrderVersion)
            {
                settings.LyricsSourceOrder = [.. DefaultLyricsSources];
                settings.LyricsSourceOrderVersion = CurrentLyricsSourceOrderVersion;
            }

            // Services added in a later version join at the end of a saved order.
            var known = settings.LyricsSourceOrder
                .Concat(DefaultLyricsSources)
                .Distinct()
                .ToList();
            settings.LyricsSourceOrder = known;
            return settings;
        }
        catch (Exception)
        {
            return new Settings { LyricsSourceOrderVersion = CurrentLyricsSourceOrderVersion };
        }
    }

    /// <summary>Whether the file names a look. A file that predates the named looks
    /// has no key, and its own size is not replaced by a preset's.</summary>
    private static bool HasSavedPreset(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.EnumerateObject().Any(property =>
                       string.Equals(property.Name, "lyricsPreset", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
