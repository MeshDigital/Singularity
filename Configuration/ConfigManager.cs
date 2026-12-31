using Microsoft.Extensions.Configuration;
using System.IO;
using System.Text.Json;
using Singularity.Services;

namespace Singularity.Configuration;

/// <summary>
/// Manages configuration loading and saving.
/// </summary>
public class ConfigManager
{
    private readonly string _configPath;
    private AppConfig _config = null!;
    // Many callers fire-and-forget SaveAsync; two saves at once collided on config.ini
    // ("being used by another process") and one was lost.
    private readonly object _saveLock = new();

    // The Spotify client secret is DPAPI-protected before it is written to config.ini (the
    // Soulseek password and Spotify refresh token are already kept in secure storage). Legacy
    // plaintext values are still read back so existing configs keep working, and are re-encrypted
    // on the next save.
    private const string ProtectedSecretPrefix = "enc:";
    private readonly ProtectedDataService _protectedData = new();

    public ConfigManager(string? configPath = null)
    {
        _configPath = configPath ?? GetDefaultConfigPath();
    }

    /// <summary>
    /// Gets the default configuration file path.
    /// </summary>
    public static string GetDefaultConfigPath()
    {
        // Optional dev override: look for config.ini in C:\temp first.
        var devPath = "C:/temp/config.ini";
        if (File.Exists(devPath))
        {
            return devPath;
        }

        // Prioritize config.ini in the application's root directory for portability.
        var localPath = Path.Combine(AppContext.BaseDirectory, "config.ini");
        if (File.Exists(localPath))
        {
            return localPath;
        }

        // Fallback to AppData for a more traditional installation.
        var appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var configDir = Path.Combine(appDataPath, "Singularity");
        Directory.CreateDirectory(configDir);
        return Path.Combine(configDir, "config.ini");
    }

    /// <summary>
    /// Loads configuration from file or creates default.
    /// </summary>
    public AppConfig Load()
    {
        if (File.Exists(_configPath))
        {
            var config = new ConfigurationBuilder()
                .AddIniFile(_configPath, optional: true, reloadOnChange: false)
                .Build();

            _config = new AppConfig
            {
                // [Soulseek]
                SoulseekServer = config["Soulseek:Server"] ?? "vps.slsknet.org",
                SoulseekPort = int.TryParse(config["Soulseek:Port"], out var sPort) ? sPort : 2242,
                Username = config["Soulseek:Username"] ?? "",
                // Password is no longer stored in config.ini for security
                ListenPort = int.TryParse(config["Soulseek:ListenPort"], out var port) ? port : 49998,
                UseUPnP = bool.TryParse(config["Soulseek:UseUPnP"], out var upnp) && upnp,
                ConnectTimeout = int.TryParse(config["Soulseek:ConnectTimeout"], out var ct) ? ct : 60000,
                SearchTimeout = int.TryParse(config["Soulseek:SearchTimeout"], out var st) ? st : 6000,
                RememberPassword = bool.TryParse(config["Soulseek:RememberPassword"], out var remember) && remember,
                AutoConnectEnabled = bool.TryParse(config["Soulseek:AutoConnectEnabled"], out var ace) && ace,

                // [Download]
                DownloadDirectory = config["Download:Directory"],
                SharedFolderPath = config["Download:SharedFolder"],
                MaxConcurrentDownloads = int.TryParse(config["Download:MaxConcurrentDownloads"], out var mcd) ? mcd : 2,
                NameFormat = config["Download:NameFormat"] ?? "{artist|filename} - {title}",
                CheckForDuplicates = !bool.TryParse(config["Download:CheckForDuplicates"], out var check) || check, // Default to true
                AutoSolveDownloadVerificationChallenges = !bool.TryParse(config["Download:AutoSolveDownloadVerificationChallenges"], out var avc) || avc, // Default true
                SearchLengthToleranceSeconds = int.TryParse(config["Download:SearchLengthToleranceSeconds"], out var tol) ? tol : 3,
                FuzzyMatchEnabled = !bool.TryParse(config["Download:FuzzyMatchEnabled"], out var fz) || fz, // Default true
                MaxSearchAttempts = int.TryParse(config["Download:MaxSearchAttempts"], out var msa) ? msa : 3,
                AutoRetryFailedDownloads = !bool.TryParse(config["Download:AutoRetryFailedDownloads"], out var arf) || arf, // Default true
                MaxDownloadRetries = int.TryParse(config["Download:MaxDownloadRetries"], out var mdr) ? mdr : 2,
                EnableMp3Fallback = !bool.TryParse(config["Download:EnableMp3Fallback"], out var emf) || emf, // Default true
                LongestPeerWaitMinutes = int.TryParse(config["Download:LongestPeerWaitMinutes"], out var lpw) ? lpw : 360,
                FreeSlotIgnoresQueueLimit = !bool.TryParse(config["Search:FreeSlotIgnoresQueueLimit"], out var fsiq) || fsiq,


                // [Spotify]
                SpotifyUsePublicOnly = !bool.TryParse(config["Spotify:SpotifyUsePublicOnly"], out var supo) || supo, // Default true
                SpotifyClientId = config["Spotify:SpotifyClientId"],
                SpotifyClientSecret = DecodeSpotifySecret(config["Spotify:SpotifyClientSecret"]),
                SpotifyUseApi = !bool.TryParse(config["Spotify:MetadataEnrichmentEnabled"], out var sua) || sua,
                SpotifyRememberAuth = !bool.TryParse(config["Spotify:SpotifyRememberAuth"], out var sra) || sra, // Default true
                SpotifyCallbackPort = int.TryParse(config["Spotify:SpotifyCallbackPort"], out var scp) ? scp : 5000,
                SpotifyRedirectUri = config["Spotify:SpotifyRedirectUri"] ?? "http://127.0.0.1:5000/callback",
                ClearSpotifyOnExit = bool.TryParse(config["Spotify:ClearSpotifyOnExit"], out var csoe) && csoe,

                // [Search] & Brain 2.0
                RankingProfile = config["Search:RankingProfile"] ?? "Balanced",
                EnableFuzzyNormalization = !bool.TryParse(config["Search:EnableFuzzyNormalization"], out var efn) || efn, // Default true
                EnableRelaxationStrategy = !bool.TryParse(config["Search:EnableRelaxationStrategy"], out var ers) || ers, // Default true
                EnableVbrFraudDetection = !bool.TryParse(config["Search:EnableVbrFraudDetection"], out var evfd) || evfd, // Default true
                RelaxationTimeoutSeconds = int.TryParse(config["Search:RelaxationTimeoutSeconds"], out var rts) ? rts : 10,
                PreferredFormats = config["Search:PreferredFormats"]?.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList() ?? new List<string> { "aiff", "aif", "flac", "wav" },
                PreferredMinBitrate = int.TryParse(config["Search:PreferredMinBitrate"], out var pmb) ? pmb : 701,
                PreferredMaxBitrate = int.TryParse(config["Search:PreferredMaxBitrate"], out var pmaxb) ? pmaxb : 0,
                SearchResponseLimit = int.TryParse(config["Search:SearchResponseLimit"], out var srl) ? srl : 100,
                SearchFileLimit = int.TryParse(config["Search:SearchFileLimit"], out var sfl) ? sfl : 100,
                MaxPeerQueueLength = int.TryParse(config["Search:MaxPeerQueueLength"], out var mpql) ? mpql : 50,
                MaxConcurrentSearches = int.TryParse(config["Search:MaxConcurrentSearches"], out var mcs) ? mcs : 3,
                MaxDiscoveryLanes = int.TryParse(config["Search:MaxDiscoveryLanes"], out var mdl) ? mdl : 5,
                MaxSearchVariations = int.TryParse(config["Search:MaxSearchVariations"], out var msv) ? msv : 2,
                StrictSearchSufficientResultCount = int.TryParse(config["Search:StrictSearchSufficientResultCount"], out var ssrc) ? ssrc : 5,
                EnableStrictHighConfidenceShortCircuit = !bool.TryParse(config["Search:EnableStrictHighConfidenceShortCircuit"], out var eshcs) || eshcs,
                EnableSearchLoadShedding = !bool.TryParse(config["Search:EnableSearchLoadShedding"], out var esls) || esls,
                ElevatedSearchPressureActiveSearches = int.TryParse(config["Search:ElevatedSearchPressureActiveSearches"], out var espas) ? espas : 3,
                CriticalSearchPressureActiveSearches = int.TryParse(config["Search:CriticalSearchPressureActiveSearches"], out var cspas) ? cspas : 5,
                ElevatedSearchResponseLimitPercent = int.TryParse(config["Search:ElevatedSearchResponseLimitPercent"], out var esrlp) ? esrlp : 75,
                CriticalSearchResponseLimitPercent = int.TryParse(config["Search:CriticalSearchResponseLimitPercent"], out var csrlp) ? csrlp : 50,
                ElevatedSearchFileLimitPercent = int.TryParse(config["Search:ElevatedSearchFileLimitPercent"], out var esflp) ? esflp : 75,
                CriticalSearchFileLimitPercent = int.TryParse(config["Search:CriticalSearchFileLimitPercent"], out var csflp) ? csflp : 50,
                ElevatedSearchExtraDelayMs = int.TryParse(config["Search:ElevatedSearchExtraDelayMs"], out var esed) ? esed : 75,
                CriticalSearchExtraDelayMs = int.TryParse(config["Search:CriticalSearchExtraDelayMs"], out var csed) ? csed : 200,
                MinSearchDurationSeconds = int.TryParse(config["Search:MinSearchDurationSeconds"], out var msds) ? msds : 5,

                // [AutoDownload] — Strict Mode
                EnableAutoDownloadStrictMode = bool.TryParse(config["AutoDownload:EnableStrictMode"], out var eadsm) && eadsm,
                AutoDownloadInitialWaitMs = int.TryParse(config["AutoDownload:InitialWaitMs"], out var adiwm) ? adiwm : 4000,
                AutoDownloadExtendedWaitMs = int.TryParse(config["AutoDownload:ExtendedWaitMs"], out var adewm) ? adewm : 20000,
                AutoDownloadAllowedExtensions = config["AutoDownload:AllowedExtensions"]?.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()
                    ?? new List<string> { "flac", "wav", "aiff", "aif", "ape", "alac" },
                AutoDownloadMinFileSizeBytes = long.TryParse(config["AutoDownload:MinFileSizeBytes"], out var admfsb) ? admfsb : 1024 * 500,
                AutoDownloadMinBitrateKbps = int.TryParse(config["AutoDownload:MinBitrateKbps"], out var admbk) ? admbk : 320,
                AutoDownloadMinMatchScore = int.TryParse(config["AutoDownload:MinMatchScore"], out var admms) ? admms : 75,
                AutoDownloadExactFirstOnly = bool.TryParse(config["AutoDownload:ExactFirstOnly"], out var adefo) && adefo,
                AutoDownloadAllowFuzzyFallback = bool.TryParse(config["AutoDownload:AllowFuzzyFallback"], out var adaff) && adaff,
                AutoDownloadDurationToleranceSeconds = int.TryParse(config["AutoDownload:DurationToleranceSeconds"], out var addts) ? addts : 3,
                AutoDownloadMaxCandidatesToScore = int.TryParse(config["AutoDownload:MaxCandidatesToScore"], out var admcts) ? admcts : 50,
                AutoDownloadExcludedPhrases = config["AutoDownload:ExcludedPhrases"] ?? "remix,cover,live,acoustic",
                AutoDownloadDiagnosticsEnabled = bool.TryParse(config["AutoDownload:DiagnosticsEnabled"], out var adde) && adde,

                // [Updates]
                EnableUpdateCheck = bool.TryParse(config["Updates:EnableCheck"], out var euc) ? euc : true,
                LastUpdateCheckUtc = DateTime.TryParse(config["Updates:LastCheckUtc"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var luc) ? luc : null,
                LastSeenUpdateVersion = config["Updates:LastSeenVersion"],

                // [Waveform]
                WaveformPalette = config["Waveform:Palette"] ?? "NeonRgb",
                WaveformShowEnergyCurve = bool.TryParse(config["Waveform:ShowEnergyCurve"], out var wsec) ? wsec : true,
                WaveformShowVocalGhost = bool.TryParse(config["Waveform:ShowVocalGhost"], out var wsvg) ? wsvg : true,
                WaveformGain = float.TryParse(config["Waveform:Gain"], System.Globalization.CultureInfo.InvariantCulture, out var wg) ? wg : 1.0f,

                // [Library] & Upgrade Scout
                LibraryColumnOrder = config["Library:ColumnOrder"] ?? "",
                LibraryNavigationCollapsed = bool.TryParse(config["Library:NavigationCollapsed"], out var navCollapsed) && navCollapsed,
                LibraryNavigationAutoHideEnabled = bool.TryParse(config["Library:NavigationAutoHideEnabled"], out var navAutoHideEnabled) && navAutoHideEnabled,
                LibraryNavigationAutoHideActivationToggleCount = int.TryParse(config["Library:NavigationAutoHideActivationToggleCount"], out var navAutoHideActivationCount)
                    ? Math.Max(2, navAutoHideActivationCount)
                    : 3,
                UseNewPlaylistSurface = bool.TryParse(config["Library:UseNewPlaylistSurface"], out var useNewPlaylistSurface) && useNewPlaylistSurface,
                UpgradeScoutEnabled = bool.TryParse(config["Library:UpgradeScoutEnabled"], out var use) && use,
                UpgradeMinBitrateThreshold = int.TryParse(config["Library:UpgradeMinBitrateThreshold"], out var umbt) ? umbt : 320,
                UpgradeMinGainKbps = int.TryParse(config["Library:UpgradeMinGainKbps"], out var umgk) ? umgk : 128,
                UpgradeAutoQueueEnabled = bool.TryParse(config["Library:UpgradeAutoQueueEnabled"], out var uaqe) && uaqe,
                EnableLibrarySharing = !bool.TryParse(config["Library:EnableLibrarySharing"], out var els) || els, // Default true
                UploadSlots = int.TryParse(config["Library:UploadSlots"], out var uslots) ? uslots : 10,
                UploadFilesPerPerson = int.TryParse(config["Library:UploadFilesPerPerson"], out var ufpp) ? ufpp : 100,
                UploadSpeedLimitKiBps = int.TryParse(config["Library:UploadSpeedLimitKiBps"], out var uspeed) ? Math.Max(0, uspeed) : 0,
                BlacklistedUsers = (config["Library:BlockedUsers"] ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                DownloadGateEnabled = bool.TryParse(config["Library:DownloadGate"], out var dgate) && dgate,
                DownloadGateMessage = Services.Sharing.DownloadGate.NormaliseMessage(config["Library:DownloadGateMessage"]),
                TrustedUsers = (config["Library:TrustedUsers"] ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),

                // [Playback]
                PlaybackCrossfadeEnabled = bool.TryParse(config["Playback:CrossfadeEnabled"], out var pce) && pce,
                PlaybackCrossfadeSeconds = double.TryParse(config["Playback:CrossfadeSeconds"], out var pcs) ? pcs : 3.0,
                PlaybackPitch = double.TryParse(config["Playback:Pitch"], out var pp) ? pp : 1.0,
                // WasapiExclusive is no longer offered (it locked the device and broke mixing) — heal it to Shared.
                AudioOutputMode = config["Playback:AudioOutputMode"] is { Length: > 0 } outMode && outMode != "WasapiExclusive" ? outMode : "WasapiShared",
                AudioOutputDeviceName = string.IsNullOrEmpty(config["Playback:AudioOutputDeviceName"]) ? null : config["Playback:AudioOutputDeviceName"],
                LoudnessNormalizationEnabled = bool.TryParse(config["Playback:LoudnessNormalizationEnabled"], out var lne) && lne,
                LoudnessNormalizationTargetLufs = double.TryParse(config["Playback:LoudnessNormalizationTargetLufs"], out var lntl) ? lntl : -14.0,

                // [Dependencies]
                IsFfmpegAvailable = bool.TryParse(config["Dependencies:IsFfmpegAvailable"], out var ifa) && ifa,
                FfmpegVersion = config["Dependencies:FfmpegVersion"] ?? "",
                
                // [Window]
                WindowWidth = double.TryParse(config["Window:Width"], out var ww) ? ww : 1400,
                WindowHeight = double.TryParse(config["Window:Height"], out var wh) ? wh : 900,
                WindowX = double.TryParse(config["Window:X"], out var wx) ? wx : double.NaN,
                WindowY = double.TryParse(config["Window:Y"], out var wy) ? wy : double.NaN,
                WindowMaximized = bool.TryParse(config["Window:Maximized"], out var wm) && wm,

                // [Dashboard]
                DashboardRightPanelWidth = double.TryParse(config["Dashboard:RightPanelWidth"], out var rpw) ? rpw : 320,
                DashboardIsNavigationCollapsed = bool.TryParse(config["Dashboard:IsNavigationCollapsed"], out var dnc) && dnc,
                DashboardIsRightPanelOpen = !bool.TryParse(config["Dashboard:IsRightPanelOpen"], out var drpo) || drpo,

                // [Layout]
                ContextPanelWidth = int.TryParse(config["Layout:ContextPanelWidth"], out var cpw) ? cpw : 400,

                // [FrequentSources]
                EnableFrequentSources = bool.TryParse(config["FrequentSources:EnableFrequentSources"], out var efs) && efs,
                FrequentSourcesStagingPath = config["FrequentSources:StagingPath"] ?? string.Empty,

                // [Import]
                ImportWebShortcuts = ParseImportWebShortcuts(config["Import:WebShortcutsJson"]),

                // [Karaoke]
                KaraokeSongFolders = config["Karaoke:SongFolders"] ?? "",
                KaraokeMicDeviceId = config["Karaoke:MicDeviceId"] ?? "",
                KaraokeMicChannel = config["Karaoke:MicChannel"] ?? "Mix",
                KaraokeMic2Enabled = bool.TryParse(config["Karaoke:Mic2Enabled"], out var mic2) && mic2,
                KaraokeMic2DeviceId = config["Karaoke:Mic2DeviceId"] ?? "",
                KaraokeMic2Channel = config["Karaoke:Mic2Channel"] ?? "Right",
                KaraokeMic3Enabled = bool.TryParse(config["Karaoke:Mic3Enabled"], out var mic3) && mic3,
                KaraokeMic3DeviceId = config["Karaoke:Mic3DeviceId"] ?? "",
                KaraokeMic3Channel = config["Karaoke:Mic3Channel"] ?? "Mix",
                KaraokeStageScreen = config["Karaoke:StageScreen"] ?? "",
                KaraokeVocals = config["Karaoke:Vocals"] ?? "Off",
                KaraokeMicMonitor = config["Karaoke:MicMonitor"] is "Low" or "Mid" or "Loud" ? config["Karaoke:MicMonitor"]! : "Off",
                KaraokeDifficulty = config["Karaoke:Difficulty"] is "Easy" or "Hard" ? config["Karaoke:Difficulty"]! : "Medium",
                KaraokeDancers = int.TryParse(config["Karaoke:Dancers"], out var dancers) ? Math.Clamp(dancers, 0, 3) : 0,
                KaraokeSingersOutOfView = bool.TryParse(config["Karaoke:SingersOutOfView"], out var outOfView) && outOfView,
                KaraokeDancerPlace = config["Karaoke:DancerPlace"] is "Behind" or "Panel" ? config["Karaoke:DancerPlace"]! : "Sides",
                KaraokeDancerLook = config["Karaoke:DancerLook"] is "Neon" or "Shadow" ? config["Karaoke:DancerLook"]! : "Costumes",
                KaraokePlayer1Name = string.IsNullOrWhiteSpace(config["Karaoke:Player1Name"]) ? "Player 1" : config["Karaoke:Player1Name"]!.Trim(),
                KaraokePlayer2Name = string.IsNullOrWhiteSpace(config["Karaoke:Player2Name"]) ? "Player 2" : config["Karaoke:Player2Name"]!.Trim(),
                KaraokePlayer3Name = string.IsNullOrWhiteSpace(config["Karaoke:Player3Name"]) ? "Player 3" : config["Karaoke:Player3Name"]!.Trim(),
                KaraokeBatchRestSeconds = int.TryParse(config["Karaoke:BatchRestSeconds"], out var batchRest) ? Math.Clamp(batchRest, 0, 600) : 3,
                KaraokeIngestFolder = config["Karaoke:IngestFolder"] ?? "",
                KaraokeIngestAllDownloads = !bool.TryParse(config["Karaoke:IngestAllDownloads"], out var ingestAll) || ingestAll,
                KaraokeUseCommunityCharts = !bool.TryParse(config["Karaoke:UseCommunityCharts"], out var community) || community,
                KaraokePhoneRemote = bool.TryParse(config["Karaoke:PhoneRemote"], out var phones) && phones,
                KaraokePhoneRequests = !bool.TryParse(config["Karaoke:PhoneRequests"], out var phoneRequests) || phoneRequests,
                KaraokeWatchedPlaylists = config["Karaoke:WatchedPlaylists"] ?? "",
                KaraokeDownloadVideos = !bool.TryParse(config["Karaoke:DownloadVideos"], out var videos) || videos,
                KaraokeInferenceFolder = config["Karaoke:InferenceFolder"] ?? "",
                KaraokeSetupSeen = bool.TryParse(config["Karaoke:SetupSeen"], out var setupSeen) && setupSeen,
                KaraokeColours = config["Karaoke:Colours"] ?? "Song",
                KaraokeTextScale = double.TryParse(config["Karaoke:TextScale"], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var textScale) ? Math.Clamp(textScale, 0.75, 2.0) : 1.0,
                KaraokeMicLatencyMs = double.TryParse(config["Karaoke:MicLatencyMs"], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var micLatency) ? micLatency : 0,

                // [Advanced]
                EnableNetworkActivityMonitor = !bool.TryParse(config["Advanced:EnableNetworkActivityMonitor"], out var enam) || enam, // Default true
            };

            // Apply defaults if loaded values are empty (for backward compatibility with old configs)
            if (string.IsNullOrEmpty(_config.SoulseekServer)) _config.SoulseekServer = "server.slsknet.org";

            // The three Safety Gates are user overrides layered on top of whatever SearchPolicy
            // preset RankingProfile/ConfigMigrationService already produced — previously these
            // toggles worked for the rest of the session but were never round-tripped through the
            // ini file at all, so they silently reverted to the profile default on every restart.
            // Only apply when the key is actually present, so a fresh install keeps the profile's
            // own default rather than being forced to true/false.
            if (bool.TryParse(config["Search:EnforceFileIntegrity"], out var efi)) _config.SearchPolicy.EnforceFileIntegrity = efi;
            if (bool.TryParse(config["Search:EnforceStrictTitleMatch"], out var estm)) _config.SearchPolicy.EnforceStrictTitleMatch = estm;
            if (bool.TryParse(config["Search:EnforceDurationMatch"], out var edm)) _config.SearchPolicy.EnforceDurationMatch = edm;
        }
        else
        {
            _config = new AppConfig();
        }

        return _config;
    }

    /// <summary>
    /// Saves configuration to file.
    /// </summary>
    public void Save(AppConfig config)
    {
        lock (_saveLock) SaveLocked(config);
    }

    private void SaveLocked(AppConfig config)
    {
        var directory = Path.GetDirectoryName(_configPath);
        if (directory != null)
            Directory.CreateDirectory(directory);

        var iniContent = new System.Text.StringBuilder();
        iniContent.AppendLine("[Soulseek]");
        iniContent.AppendLine($"Server = {config.SoulseekServer}");
        iniContent.AppendLine($"Port = {config.SoulseekPort}");
        iniContent.AppendLine($"Username = {config.Username}");
        iniContent.AppendLine($"ListenPort = {config.ListenPort}");
        iniContent.AppendLine($"UseUPnP = {config.UseUPnP}");
        iniContent.AppendLine($"ConnectTimeout = {config.ConnectTimeout}");
        iniContent.AppendLine($"SearchTimeout = {config.SearchTimeout}");
        iniContent.AppendLine($"RememberPassword = {config.RememberPassword}");
        iniContent.AppendLine($"AutoConnectEnabled = {config.AutoConnectEnabled}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Download]");
        iniContent.AppendLine($"Directory = {config.DownloadDirectory}");
        iniContent.AppendLine($"SharedFolder = {config.SharedFolderPath}");
        iniContent.AppendLine($"MaxConcurrentDownloads = {config.MaxConcurrentDownloads}");
        iniContent.AppendLine($"NameFormat = {config.NameFormat}");
        iniContent.AppendLine($"CheckForDuplicates = {config.CheckForDuplicates}");
        iniContent.AppendLine($"AutoSolveDownloadVerificationChallenges = {config.AutoSolveDownloadVerificationChallenges}");
        iniContent.AppendLine($"SearchLengthToleranceSeconds = {config.SearchLengthToleranceSeconds}");
        iniContent.AppendLine($"FuzzyMatchEnabled = {config.FuzzyMatchEnabled}");
        iniContent.AppendLine($"MaxSearchAttempts = {config.MaxSearchAttempts}");
        iniContent.AppendLine($"AutoRetryFailedDownloads = {config.AutoRetryFailedDownloads}");
        iniContent.AppendLine($"MaxDownloadRetries = {config.MaxDownloadRetries}");
        iniContent.AppendLine($"EnableMp3Fallback = {config.EnableMp3Fallback}");
        iniContent.AppendLine($"LongestPeerWaitMinutes = {config.LongestPeerWaitMinutes}");


        iniContent.AppendLine();
        iniContent.AppendLine("[Search]");
        iniContent.AppendLine($"EnableFuzzyNormalization = {config.EnableFuzzyNormalization}");
        iniContent.AppendLine($"EnableRelaxationStrategy = {config.EnableRelaxationStrategy}");
        iniContent.AppendLine($"EnableVbrFraudDetection = {config.EnableVbrFraudDetection}");
        iniContent.AppendLine($"RelaxationTimeoutSeconds = {config.RelaxationTimeoutSeconds}");
        iniContent.AppendLine($"PreferredFormats = {(config.PreferredFormats != null ? string.Join(",", config.PreferredFormats) : "aiff,aif,flac,wav")}");
        iniContent.AppendLine($"PreferredMinBitrate = {config.PreferredMinBitrate}");
        iniContent.AppendLine($"PreferredMaxBitrate = {config.PreferredMaxBitrate}");
        iniContent.AppendLine($"SearchResponseLimit = {config.SearchResponseLimit}");
        iniContent.AppendLine($"SearchFileLimit = {config.SearchFileLimit}");
        iniContent.AppendLine($"MaxPeerQueueLength = {config.MaxPeerQueueLength}");
        iniContent.AppendLine($"MaxConcurrentSearches = {config.MaxConcurrentSearches}");
        iniContent.AppendLine($"MaxDiscoveryLanes = {config.MaxDiscoveryLanes}");
        iniContent.AppendLine($"MaxSearchVariations = {config.MaxSearchVariations}");
        iniContent.AppendLine($"StrictSearchSufficientResultCount = {Math.Max(1, config.StrictSearchSufficientResultCount)}");
        iniContent.AppendLine($"EnableStrictHighConfidenceShortCircuit = {config.EnableStrictHighConfidenceShortCircuit}");
        iniContent.AppendLine($"EnableSearchLoadShedding = {config.EnableSearchLoadShedding}");
        iniContent.AppendLine($"ElevatedSearchPressureActiveSearches = {Math.Max(1, config.ElevatedSearchPressureActiveSearches)}");
        iniContent.AppendLine($"CriticalSearchPressureActiveSearches = {Math.Max(config.ElevatedSearchPressureActiveSearches, config.CriticalSearchPressureActiveSearches)}");
        iniContent.AppendLine($"ElevatedSearchResponseLimitPercent = {Math.Clamp(config.ElevatedSearchResponseLimitPercent, 10, 100)}");
        iniContent.AppendLine($"CriticalSearchResponseLimitPercent = {Math.Clamp(config.CriticalSearchResponseLimitPercent, 10, 100)}");
        iniContent.AppendLine($"ElevatedSearchFileLimitPercent = {Math.Clamp(config.ElevatedSearchFileLimitPercent, 10, 100)}");
        iniContent.AppendLine($"CriticalSearchFileLimitPercent = {Math.Clamp(config.CriticalSearchFileLimitPercent, 10, 100)}");
        iniContent.AppendLine($"ElevatedSearchExtraDelayMs = {Math.Max(0, config.ElevatedSearchExtraDelayMs)}");
        iniContent.AppendLine($"CriticalSearchExtraDelayMs = {Math.Max(0, config.CriticalSearchExtraDelayMs)}");
        iniContent.AppendLine($"MinSearchDurationSeconds = {config.MinSearchDurationSeconds}");
        iniContent.AppendLine($"FreeSlotIgnoresQueueLimit = {config.FreeSlotIgnoresQueueLimit}");
        // Was previously written under a "[MusicalIntelligence]" section that Load() never reads
        // (it reads "Search:RankingProfile") — the strategy-card selection never survived a
        // restart because of this section-name mismatch. Moved here to match what's actually read.
        iniContent.AppendLine($"RankingProfile = {config.RankingProfile}");
        iniContent.AppendLine($"EnforceFileIntegrity = {config.SearchPolicy.EnforceFileIntegrity}");
        iniContent.AppendLine($"EnforceStrictTitleMatch = {config.SearchPolicy.EnforceStrictTitleMatch}");
        iniContent.AppendLine($"EnforceDurationMatch = {config.SearchPolicy.EnforceDurationMatch}");

        iniContent.AppendLine();
        iniContent.AppendLine("[AutoDownload]");
        iniContent.AppendLine($"EnableStrictMode = {config.EnableAutoDownloadStrictMode}");
        iniContent.AppendLine($"InitialWaitMs = {config.AutoDownloadInitialWaitMs}");
        iniContent.AppendLine($"ExtendedWaitMs = {config.AutoDownloadExtendedWaitMs}");
        iniContent.AppendLine($"AllowedExtensions = {(config.AutoDownloadAllowedExtensions != null ? string.Join(",", config.AutoDownloadAllowedExtensions) : "flac,wav,aiff,aif,ape,alac")}");
        iniContent.AppendLine($"MinFileSizeBytes = {config.AutoDownloadMinFileSizeBytes}");
        iniContent.AppendLine($"MinBitrateKbps = {config.AutoDownloadMinBitrateKbps}");
        iniContent.AppendLine($"MinMatchScore = {config.AutoDownloadMinMatchScore}");
        iniContent.AppendLine($"ExactFirstOnly = {config.AutoDownloadExactFirstOnly}");
        iniContent.AppendLine($"AllowFuzzyFallback = {config.AutoDownloadAllowFuzzyFallback}");
        iniContent.AppendLine($"DurationToleranceSeconds = {config.AutoDownloadDurationToleranceSeconds}");
        iniContent.AppendLine($"MaxCandidatesToScore = {config.AutoDownloadMaxCandidatesToScore}");
        iniContent.AppendLine($"ExcludedPhrases = {config.AutoDownloadExcludedPhrases}");
        iniContent.AppendLine($"DiagnosticsEnabled = {config.AutoDownloadDiagnosticsEnabled}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Updates]");
        iniContent.AppendLine($"EnableCheck = {config.EnableUpdateCheck}");
        if (config.LastUpdateCheckUtc.HasValue)
            iniContent.AppendLine($"LastCheckUtc = {config.LastUpdateCheckUtc.Value.ToString("o", System.Globalization.CultureInfo.InvariantCulture)}");
        if (!string.IsNullOrEmpty(config.LastSeenUpdateVersion))
            iniContent.AppendLine($"LastSeenVersion = {config.LastSeenUpdateVersion}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Waveform]");
        iniContent.AppendLine($"Palette = {config.WaveformPalette}");
        iniContent.AppendLine($"ShowEnergyCurve = {config.WaveformShowEnergyCurve}");
        iniContent.AppendLine($"ShowVocalGhost = {config.WaveformShowVocalGhost}");
        iniContent.AppendLine($"Gain = {config.WaveformGain.ToString(System.Globalization.CultureInfo.InvariantCulture)}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Spotify]");
        iniContent.AppendLine($"SpotifyClientId = {config.SpotifyClientId}");
        iniContent.AppendLine($"SpotifyClientSecret = {EncodeSpotifySecret(config.SpotifyClientSecret)}");
        iniContent.AppendLine($"SpotifyUsePublicOnly = {config.SpotifyUsePublicOnly}");
        iniContent.AppendLine($"SpotifyCallbackPort = {config.SpotifyCallbackPort}");
        iniContent.AppendLine($"SpotifyRedirectUri = {config.SpotifyRedirectUri}");
        iniContent.AppendLine($"SpotifyRememberAuth = {config.SpotifyRememberAuth}");
        iniContent.AppendLine($"MetadataEnrichmentEnabled = {config.SpotifyUseApi}");
        iniContent.AppendLine($"ClearSpotifyOnExit = {config.ClearSpotifyOnExit}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Library]");
        iniContent.AppendLine($"ColumnOrder = {config.LibraryColumnOrder}");
        iniContent.AppendLine($"NavigationCollapsed = {config.LibraryNavigationCollapsed}");
        iniContent.AppendLine($"NavigationAutoHideEnabled = {config.LibraryNavigationAutoHideEnabled}");
        iniContent.AppendLine($"NavigationAutoHideActivationToggleCount = {Math.Max(2, config.LibraryNavigationAutoHideActivationToggleCount)}");
        iniContent.AppendLine($"UseNewPlaylistSurface = {config.UseNewPlaylistSurface}");
        iniContent.AppendLine($"UpgradeScoutEnabled = {config.UpgradeScoutEnabled}");
        iniContent.AppendLine($"UpgradeMinBitrateThreshold = {config.UpgradeMinBitrateThreshold}");
        iniContent.AppendLine($"UpgradeMinGainKbps = {config.UpgradeMinGainKbps}");
        iniContent.AppendLine($"UpgradeAutoQueueEnabled = {config.UpgradeAutoQueueEnabled}");
        iniContent.AppendLine($"EnableLibrarySharing = {config.EnableLibrarySharing}");
        iniContent.AppendLine($"UploadSlots = {config.UploadSlots}");
        iniContent.AppendLine($"UploadFilesPerPerson = {config.UploadFilesPerPerson}");
        iniContent.AppendLine($"UploadSpeedLimitKiBps = {config.UploadSpeedLimitKiBps}");
        iniContent.AppendLine($"BlockedUsers = {string.Join(",", config.BlacklistedUsers.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()))}");
        iniContent.AppendLine($"DownloadGate = {config.DownloadGateEnabled}");
        iniContent.AppendLine($"DownloadGateMessage = {Services.Sharing.DownloadGate.NormaliseMessage(config.DownloadGateMessage)}");
        iniContent.AppendLine($"TrustedUsers = {string.Join(",", config.TrustedUsers.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()))}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Playback]");
        iniContent.AppendLine($"CrossfadeEnabled = {config.PlaybackCrossfadeEnabled}");
        iniContent.AppendLine($"CrossfadeSeconds = {config.PlaybackCrossfadeSeconds}");
        iniContent.AppendLine($"Pitch = {config.PlaybackPitch}");
        iniContent.AppendLine($"AudioOutputMode = {config.AudioOutputMode}");
        iniContent.AppendLine($"AudioOutputDeviceName = {config.AudioOutputDeviceName}");
        iniContent.AppendLine($"LoudnessNormalizationEnabled = {config.LoudnessNormalizationEnabled}");
        iniContent.AppendLine($"LoudnessNormalizationTargetLufs = {config.LoudnessNormalizationTargetLufs}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Dependencies]");
        iniContent.AppendLine($"IsFfmpegAvailable = {config.IsFfmpegAvailable}");
        iniContent.AppendLine($"FfmpegVersion = {config.FfmpegVersion}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Window]");
        iniContent.AppendLine($"Width = {config.WindowWidth}");
        iniContent.AppendLine($"Height = {config.WindowHeight}");
        iniContent.AppendLine($"X = {config.WindowX}");
        iniContent.AppendLine($"Y = {config.WindowY}");
        iniContent.AppendLine($"Maximized = {config.WindowMaximized}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Dashboard]");
        iniContent.AppendLine($"RightPanelWidth = {config.DashboardRightPanelWidth}");
        iniContent.AppendLine($"IsNavigationCollapsed = {config.DashboardIsNavigationCollapsed}");
        iniContent.AppendLine($"IsRightPanelOpen = {config.DashboardIsRightPanelOpen}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Layout]");
        iniContent.AppendLine($"ContextPanelWidth = {config.ContextPanelWidth}");
        iniContent.AppendLine();
        iniContent.AppendLine("[FrequentSources]");
        iniContent.AppendLine($"EnableFrequentSources = {config.EnableFrequentSources}");
        iniContent.AppendLine($"StagingPath = {config.FrequentSourcesStagingPath}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Import]");
        iniContent.AppendLine($"WebShortcutsJson = {SerializeImportWebShortcuts(config.ImportWebShortcuts)}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Karaoke]");
        iniContent.AppendLine($"SongFolders = {config.KaraokeSongFolders}");
        iniContent.AppendLine($"MicDeviceId = {config.KaraokeMicDeviceId}");
        iniContent.AppendLine($"MicChannel = {config.KaraokeMicChannel}");
        iniContent.AppendLine($"Mic2Enabled = {config.KaraokeMic2Enabled}");
        iniContent.AppendLine($"Mic2DeviceId = {config.KaraokeMic2DeviceId}");
        iniContent.AppendLine($"Mic2Channel = {config.KaraokeMic2Channel}");
        iniContent.AppendLine($"Mic3Enabled = {config.KaraokeMic3Enabled}");
        iniContent.AppendLine($"Mic3DeviceId = {config.KaraokeMic3DeviceId}");
        iniContent.AppendLine($"Mic3Channel = {config.KaraokeMic3Channel}");
        iniContent.AppendLine($"StageScreen = {config.KaraokeStageScreen}");
        iniContent.AppendLine($"Vocals = {config.KaraokeVocals}");
        iniContent.AppendLine($"MicMonitor = {config.KaraokeMicMonitor}");
        iniContent.AppendLine($"Difficulty = {config.KaraokeDifficulty}");
        iniContent.AppendLine($"Dancers = {config.KaraokeDancers}");
        iniContent.AppendLine($"SingersOutOfView = {config.KaraokeSingersOutOfView}");
        iniContent.AppendLine($"DancerPlace = {config.KaraokeDancerPlace}");
        iniContent.AppendLine($"DancerLook = {config.KaraokeDancerLook}");
        iniContent.AppendLine($"Player1Name = {config.KaraokePlayer1Name}");
        iniContent.AppendLine($"Player2Name = {config.KaraokePlayer2Name}");
        iniContent.AppendLine($"Player3Name = {config.KaraokePlayer3Name}");
        iniContent.AppendLine($"BatchRestSeconds = {config.KaraokeBatchRestSeconds}");
        iniContent.AppendLine($"IngestFolder = {config.KaraokeIngestFolder}");
        iniContent.AppendLine($"IngestAllDownloads = {config.KaraokeIngestAllDownloads}");
        iniContent.AppendLine($"UseCommunityCharts = {config.KaraokeUseCommunityCharts}");
        iniContent.AppendLine($"PhoneRemote = {config.KaraokePhoneRemote}");
        iniContent.AppendLine($"PhoneRequests = {config.KaraokePhoneRequests}");
        iniContent.AppendLine($"WatchedPlaylists = {config.KaraokeWatchedPlaylists}");
        iniContent.AppendLine($"DownloadVideos = {config.KaraokeDownloadVideos}");
        iniContent.AppendLine($"InferenceFolder = {config.KaraokeInferenceFolder}");
        iniContent.AppendLine($"SetupSeen = {config.KaraokeSetupSeen}");
        iniContent.AppendLine($"Colours = {config.KaraokeColours}");
        iniContent.AppendLine($"TextScale = {config.KaraokeTextScale.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}");
        iniContent.AppendLine($"MicLatencyMs = {config.KaraokeMicLatencyMs.ToString("0", System.Globalization.CultureInfo.InvariantCulture)}");

        iniContent.AppendLine();
        iniContent.AppendLine("[Advanced]");
        iniContent.AppendLine($"EnableNetworkActivityMonitor = {config.EnableNetworkActivityMonitor}");

        WriteAtomically(_configPath, iniContent.ToString());
        _config = config;
    }

    /// <summary>
    /// Writes to a temporary file and swaps it in, so a crash halfway can't leave a cut-off config.ini. Tries again
    /// for a moment when another program (a sync client, a virus scanner) holds the file.
    /// </summary>
    private static void WriteAtomically(string path, string contents)
    {
        var tempPath = path + ".tmp";
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.WriteAllText(tempPath, contents);
                File.Move(tempPath, path, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(50 * attempt);
            }
        }
    }

    public AppConfig GetCurrent() => _config;

    /// <summary>
    /// Saves on a background thread. Doesn't throw when the file can't be written: most callers don't wait for it.
    /// The change stays in memory and goes out with the next save.
    /// </summary>
    public async Task SaveAsync(AppConfig config)
    {
        try
        {
            await Task.Run(() => Save(config));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(ex, "[ConfigManager] Saving {Path} failed; the change is written with the next save", _configPath);
        }
    }

    private static List<string> ParseImportWebShortcuts(string? json)
    {
        var fallback = new List<string>
        {
            "1001Tracklists|https://www.1001tracklists.com/",
            "Beatport|https://www.beatport.com/",
            "SoundCloud|https://soundcloud.com/"
        };

        if (string.IsNullOrWhiteSpace(json))
            return fallback;

        try
        {
            var parsed = JsonSerializer.Deserialize<List<string>>(json);
            return parsed == null || parsed.Count == 0 ? fallback : parsed;
        }
        catch
        {
            return fallback;
        }
    }

    private static string SerializeImportWebShortcuts(List<string>? items)
    {
        var value = items?.Where(i => !string.IsNullOrWhiteSpace(i)).ToList() ?? new List<string>();
        return JsonSerializer.Serialize(value);
    }

    /// <summary>DPAPI-protects the Spotify client secret before it is persisted to config.ini.</summary>
    private string? EncodeSpotifySecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret)) return secret;

        var protectedValue = _protectedData.Protect(secret);
        if (protectedValue == null)
        {
            // Non-Windows dev only — DPAPI isn't available there. The shipped Windows build always protects.
            Serilog.Log.Warning("[ConfigManager] Secure storage unavailable; Spotify client secret will be saved unencrypted.");
            return secret;
        }

        return ProtectedSecretPrefix + protectedValue;
    }

    /// <summary>
    /// Reads back the Spotify client secret. Encrypted values (the <c>enc:</c> prefix) are
    /// decrypted; legacy plaintext values pass through unchanged and are re-encrypted on save.
    /// </summary>
    private string? DecodeSpotifySecret(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return stored;
        if (!stored.StartsWith(ProtectedSecretPrefix, StringComparison.Ordinal)) return stored;

        var unprotected = _protectedData.Unprotect(stored[ProtectedSecretPrefix.Length..]);
        if (unprotected == null)
        {
            Serilog.Log.Warning("[ConfigManager] Failed to decrypt the Spotify client secret (wrong user context or corrupted data); it will be cleared.");
        }
        return unprotected;
    }
}
