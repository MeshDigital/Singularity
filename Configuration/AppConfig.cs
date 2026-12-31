using Singularity.Models;

namespace Singularity.Configuration;


/// <summary>
/// Application configuration settings.
/// </summary>
public class AppConfig
{
    public string? Username { get; set; }
    public string? Password { get; set; }
    public bool RememberPassword { get; set; }
    public bool AutoConnectEnabled { get; set; }

    /// <summary>UltraStar song folders for the karaoke game, separated by ';'. Read-only to the app.</summary>
    public string KaraokeSongFolders { get; set; } = "";

    /// <summary>WASAPI endpoint id of the singing microphone; empty = the Windows default recording device.</summary>
    public string KaraokeMicDeviceId { get; set; } = "";

    /// <summary>Microphone input latency in ms, measured by the click test in Mic setup; subtracted from every reading.</summary>
    public double KaraokeMicLatencyMs { get; set; }

    /// <summary>Player 1's channel on that device: Mix, Left or Right (Left/Right for two-mic adapters).</summary>
    public string KaraokeMicChannel { get; set; } = "Mix";

    /// <summary>Whether a second singer plays.</summary>
    public bool KaraokeMic2Enabled { get; set; }

    /// <summary>Player 2's device; may be the same device as player 1 on another channel.</summary>
    public string KaraokeMic2DeviceId { get; set; } = "";

    public string KaraokeMic2Channel { get; set; } = "Right";

    /// <summary>Whether a third singer plays (e.g. a USB mic next to a two-mic SingStar adapter).</summary>
    public bool KaraokeMic3Enabled { get; set; }

    /// <summary>Player 3's device; may share a device with another player on another channel.</summary>
    public string KaraokeMic3DeviceId { get; set; } = "";

    public string KaraokeMic3Channel { get; set; } = "Mix";

    /// <summary>Display the sing stage goes full screen on ("x,y" of its desktop position); empty = the main window.</summary>
    public string KaraokeStageScreen { get; set; } = "";

    /// <summary>Original vocals while singing, when the song has separated stems: Off, Guide (quiet) or Full.</summary>
    public string KaraokeVocals { get; set; } = "Off";

    /// <summary>The singers' microphones through the speakers, over the song: Off, Low, Mid or Loud.</summary>
    public string KaraokeMicMonitor { get; set; } = "Off";

    /// <summary>How close to the note singing has to be: Easy (2 semitones), Medium (1) or Hard (exact).</summary>
    public string KaraokeDifficulty { get; set; } = "Medium";

    /// <summary>Background dancers per singer, seen by a Kinect V2: 0 (off) to 3.</summary>
    public int KaraokeDancers { get; set; }

    /// <summary>The singers stand where the Kinect doesn't see them, so all six people it can follow may dance.</summary>
    public bool KaraokeSingersOutOfView { get; set; }

    /// <summary>Where the dancers on screen are: Sides, Behind (the notes) or Panel; and how they are drawn: Costumes, Neon or Shadow.</summary>
    public string KaraokeDancerPlace { get; set; } = "Sides";
    public string KaraokeDancerLook { get; set; } = "Costumes";

    /// <summary>Singer names for the high scores (players 1 to 3).</summary>
    public string KaraokePlayer1Name { get; set; } = "Player 1";
    public string KaraokePlayer2Name { get; set; } = "Player 2";
    public string KaraokePlayer3Name { get; set; } = "Player 3";

    /// <summary>Size of everything drawn on the sing stage (lyrics, scores, ratings, notes), 0.75-2.0.</summary>
    public double KaraokeTextScale { get; set; } = 1.0;

    /// <summary>The colours behind the karaoke pages: "Song", a gradient's name, or "Own:hue:hue" (see StageColours).</summary>
    public string KaraokeColours { get; set; } = "Song";

    /// <summary>Seconds of rest between songs when removing vocals for the whole collection (lets a laptop GPU cool).</summary>
    public int KaraokeBatchRestSeconds { get; set; } = 3;

    /// <summary>
    /// Where songs made from Spotify links are written (one folder per song). Empty: the default,
    /// see <see cref="Services.Karaoke.KaraokeLibrary.IngestFolder"/>. It is also scanned as a song folder.
    /// </summary>
    public string KaraokeIngestFolder { get; set; } = "";

    /// <summary>
    /// Every finished download (Import tab, Search, …) becomes a karaoke song, not only links added on the
    /// Add songs page. Songs already in the karaoke collection are skipped.
    /// </summary>
    public bool KaraokeIngestAllDownloads { get; set; } = true;

    /// <summary>Use a community chart from USDB when there is a good one, before making an AI chart.</summary>
    public bool KaraokeUseCommunityCharts { get; set; } = true;

    /// <summary>Phones on this network may browse the songs and queue themselves (a QR code shows on the projector). Off by default.</summary>
    public bool KaraokePhoneRemote { get; set; }

    /// <summary>Guests' phones may also ask for songs the collection doesn't have; they are downloaded and made by themselves.</summary>
    public bool KaraokePhoneRequests { get; set; } = true;

    /// <summary>Spotify playlists checked now and then for new songs, as "https://open.spotify.com/playlist/{id}" joined with " | ".</summary>
    public string KaraokeWatchedPlaylists { get; set; } = "";

    /// <summary>Look for the music video on YouTube (yt-dlp) for new songs.</summary>
    public bool KaraokeDownloadVideos { get; set; } = true;

    /// <summary>The AI worker's folder (holding .venv), when it isn't next to the app.</summary>
    public string KaraokeInferenceFolder { get; set; } = "";

    /// <summary>The first-start setup was shown and left; it stays available in Settings.</summary>
    public bool KaraokeSetupSeen { get; set; }
    public int ListenPort { get; set; } = 49998;
    public bool UseUPnP { get; set; } = false;
    public int ConnectTimeout { get; set; } = 60000; // ms
    public int SearchTimeout { get; set; } = 6000; // ms of quiet before a search ends. Measured in ORBIT: 20 s found no extra tracks and doubled the time per list.
    public int SearchAccumulatorWindowSeconds { get; set; } = 15; // was 30 — cap desperate-lane accumulation; accumulatorShortCircuit handles early exits for normal lanes
    public int MaxConcurrentSearches { get; set; } = 3; // Throttling to prevent bans and running out of sockets
    public int MaxDiscoveryLanes { get; set; } = 5; // Concurrent discovery jobs for seeker pipeline
    public int MaxSearchVariations { get; set; } = 3; // Cap cascade fan-out to avoid flooding (3 = Strict/Standard/Desperate)
    public int StrictSearchSufficientResultCount { get; set; } = 5; // Strict-first: skip relaxed variations when enough strict hits were found
    public bool EnableStrictHighConfidenceShortCircuit { get; set; } = true; // Skip relaxed variations when strict lane yields a high-confidence winner
    public bool EnableStrictSufficientResultShortCircuit { get; set; } = true; // Stop after strict variation when enough good results found
    public bool EnableFastClearanceEarlyExit { get; set; } = true; // Fast-clearance yields first idle-peer winner immediately
    public int SearchThrottleDelayMs { get; set; } = 200; // Protocol pacing to prevent flood protection
    public bool EnableSearchLoadShedding { get; set; } = true;
    // Elevated: fires when enough parallel searches are running that we risk Soulseek throttling.
    // With MaxDiscoveryLanes=5 and typical multi-track batches, keep this above the lane count.
    public int ElevatedSearchPressureActiveSearches { get; set; } = 6;   // was 3 — too low, triggered on any modest batch
    public int CriticalSearchPressureActiveSearches { get; set; } = 10;  // was 5 — caused variationCap=1 lockout with only 5 searches
    public int ElevatedSearchResponseLimitPercent { get; set; } = 85;    // was 75
    public int CriticalSearchResponseLimitPercent { get; set; } = 65;    // was 50
    public int ElevatedSearchFileLimitPercent { get; set; } = 85;        // was 75
    public int CriticalSearchFileLimitPercent { get; set; } = 65;        // was 50
    public int ElevatedSearchExtraDelayMs { get; set; } = 75;
    public int CriticalSearchExtraDelayMs { get; set; } = 200;
    public int SearchTokenBucketCapacity { get; set; } = 1;
    // Sustained rate = 1 search per refill interval (capacity=1, no bursting).
    // Was 3500/4000/5000ms (~68/4min at baseline) — well above Soulseek's observed
    // ~25-30 searches per 4-minute-window ban threshold. Widened to keep the sustained
    // rate inside that safe band even under Normal pressure, escalating further as
    // pressure rises.
    public int SearchTokenBucketRefillMs { get; set; } = 9000;
    /// <summary>The pace while Soulseek seems to hold our searches back (see SearchLoadSheddingPolicy.PaceMs).</summary>
    public int ThrottledSearchTokenBucketRefillMs { get; set; } = 12000;
    // Outgoing private/room chat messages had no rate limiting at all (unlike search above),
    // despite Soulseek's own ban notice explicitly naming "flood chat rooms or private chat with
    // many messages" as a ban trigger. Capacity allows a small natural burst (e.g. the gate-bot
    // auto-responder replying to several already-queued peers back-to-back); refill caps the
    // sustained rate to roughly 1 message/second, well under anything a real conversation needs.
    public int MessageTokenBucketCapacity { get; set; } = 5;
    public int MessageTokenBucketRefillMs { get; set; } = 900;
    // Live feed of every outbound network call (Soulseek + HTTP + raw sockets/DNS), surfaced in
    // Settings → Advanced → Network Activity. Local-only, default on since it's the tool used to
    // diagnose ban-causing traffic patterns; overhead is connection/request-level only.
    public bool EnableNetworkActivityMonitor { get; set; } = true;
    public int SearchResponseLimit { get; set; } = 200; // was 100 — at Critical (65%) this gives ~130, enough for meaningful ranking
    public int SearchFileLimit { get; set; } = 200; // was 100
    public int SearchHardResultCap { get; set; } = 10000; // Absolute per-search circuit breaker for accepted candidates
    public int SearchHardFileCap { get; set; } = 50000; // Absolute per-search circuit breaker for inbound files (0 disables)
    public int MaxPeerQueueLength { get; set; } = 50; // Ignore peers with very long queue lengths
    public int MinSearchDurationSeconds { get; set; } = 5; // matches ConfigManager's fallback; Brain buffer floor (halved in DownloadDiscoveryService, clamped 6-15s): gives distant/slower peers real time to answer before a speculative silver-match accept short-circuits the wait
    /// <summary>A peer with a free upload slot is accepted whatever its queue length. Temporary off switch
    /// for one release (ini only), in case the measured gain doesn't hold for everyone.</summary>
    public bool FreeSlotIgnoresQueueLimit { get; set; } = true;
    public int MinLosslessSearchDurationSeconds { get; set; } = 10; // was 20 — accumulator short-circuit handles fast exits; 10s is the fallback for scarce tracks
    public bool EnableSpeculativeEarlyAccept { get; set; } = true; // Accept silver match after minSearchDuration window; avoids waiting full buffer for good-enough results
    public bool EnableAutoAcquireOnImport { get; set; } = false; // Auto-acquire imported Spotify Ghost tracks
    // GhostAcquisitionOrchestrator's background sweep only starts when DownloadManager.IsQueueIdle
    // (nothing pending/searching/downloading) — avoids competing with the user's own active
    // searches for search bandwidth. Default on since idle-gating is strictly safer than the old
    // always-on behavior; this is a safety valve to restore the old behavior if needed.
    public bool EnableIdleGhostAcquisition { get; set; } = true;
    public bool EnableGoldenEarlyExit { get; set; } = true; // Golden FLAC hit (score≥85, >700kbps, queue=0) cancels the lane immediately
    public bool EnableFastLaneEarlyExit { get; set; } = true; // Idle peer winner cancels the lane immediately; avoids waiting for the rest of the stream
    public bool EnableQuickStrikeEarlyExit { get; set; } = true; // Score>95 exits the tier immediately without waiting for full buffer
    public bool EnableAccumulatorPerfectMatchShortCircuit { get; set; } = true; // Breaks collection loop when a perfect candidate arrives; most impactful speed-up
    public bool EnableMp3Fallback { get; set; } = true; // Allow MP3 download when lossless is unavailable; set false for strict lossless-only
    public bool EnableHedgedDownloadFailover { get; set; } = false; // Disabled — use single best match only
    public bool IsSoulseekSupporter { get; set; } = false;
    public int SupporterSearchLaneMultiplier { get; set; } = 2;
    public string? DownloadDirectory { get; set; }
    public string? SharedFolderPath { get; set; }
    public bool EnableLibrarySharing { get; set; } = true; // Reciprocal sharing improves reputation
    /// <summary>How many people Singularity uploads to at once (1–20). Each person gets one upload at a time.</summary>
    public int UploadSlots { get; set; } = 10;
    /// <summary>How many files one person may have waiting or uploading; past it Singularity answers "Too many files".</summary>
    public int UploadFilesPerPerson { get; set; } = 100;
    /// <summary>Total upload speed limit in KB/s (kibibytes); 0 is no limit.</summary>
    public int UploadSpeedLimitKiBps { get; set; } = 0;
    /// <summary>
    /// Ask for a word in chat before someone downloads: their files wait until they reply, and a reply
    /// lets them through for 7 days. Off by default. Saved as [Library] DownloadGate.
    /// </summary>
    public bool DownloadGateEnabled { get; set; } = false;
    /// <summary>
    /// The user's own chat message with the word; empty for the standard one. {word} becomes the word,
    /// {days} the days an unlock lasts. Saved as [Library] DownloadGateMessage.
    /// </summary>
    public string DownloadGateMessage { get; set; } = string.Empty;
    /// <summary>People who skip the download word check. Saved as [Library] TrustedUsers.</summary>
    public List<string> TrustedUsers { get; set; } = new();
    public int MaxConcurrentDownloads { get; set; } = 3; // Fewer connections at once keeps Windows from running out of sockets
    public string? NameFormat { get; set; } = "{artist|filename} - {title}";
    public bool CheckForDuplicates { get; set; } = true;
    public bool AutoSolveDownloadVerificationChallenges { get; set; } = true; // Auto-reply to peer "reply with this word to unlock downloads" gate-bots, only when there's a recent download attempt with that peer

    // Playback (persisted so crossfade/pitch survive an app restart)
    public bool PlaybackCrossfadeEnabled { get; set; } = false;
    public double PlaybackCrossfadeSeconds { get; set; } = 3.0;
    public double PlaybackPitch { get; set; } = 1.0;

    /// <summary>One of WaveOut / WasapiShared / WasapiExclusive / Asio — see <see cref="Services.Audio.AudioOutputMode"/>. Stored as a string so Configuration doesn't need a compile-time dependency on the Services.Audio enum.</summary>
    public string AudioOutputMode { get; set; } = "WasapiShared";
    /// <summary>Friendly device/driver name for the selected output mode; null = system default output device.</summary>
    public string? AudioOutputDeviceName { get; set; }
    /// <summary>Normalizes playback loudness using each track's already-analyzed integrated loudness (LUFS), the same technique as ReplayGain — off by default since it changes perceived volume relative to unnormalized playback.</summary>
    public bool LoudnessNormalizationEnabled { get; set; } = false;
    /// <summary>Target integrated loudness in LUFS that normalization aims for. -14 LUFS matches Spotify/YouTube's streaming target.</summary>
    public double LoudnessNormalizationTargetLufs { get; set; } = -14.0;
    public List<string> ImportWebShortcuts { get; set; } = new()
    {
        "1001Tracklists|https://www.1001tracklists.com/",
        "Beatport|https://www.beatport.com/",
        "SoundCloud|https://soundcloud.com/"
    };

    // Soulseek Network Settings (matches Soulseek.NET library defaults)
    public string SoulseekServer { get; set; } = "server.slsknet.org"; 
    public int SoulseekPort { get; set; } = 2242;
    /// <summary>
    /// The number Singularity signs in to Soulseek with. Soulseek.NET 10's extra terms ask every program for one of
    /// its own; 760 to 7,699,999 belong to slskd and 7702026 is ORBIT's. A constant, so no saved setting changes it.
    /// </summary>
    public const int SoulseekMinorVersion = 7702027;
    
    // File preference conditions
    public List<string>? PreferredFormats { get; set; } = new() { "aiff", "aif", "flac", "wav" };
    public int PreferredMinBitrate { get; set; } = 701; // Strict lossless profile: >700kbps
    public int PreferredMaxBitrate { get; set; } = 0; // 0 = no limit
    public int PreferredMaxSampleRate { get; set; } = 48000; // Hz
    public string? PreferredLengthTolerance { get; set; } = "3"; // seconds
    
    // Spotify integration
    public string? SpotifyClientId { get; set; }
    public string? SpotifyClientSecret { get; set; }
    public bool SpotifyUseApi { get; set; } = true; // Circuit Breaker handles 403s gracefully
    public bool SpotifyUsePublicOnly { get; set; } = false; // Use authenticated API for accurate searches
    
    // Spotify OAuth settings
    public string SpotifyRedirectUri { get; set; } = "http://127.0.0.1:5000/callback";
    public int SpotifyCallbackPort { get; set; } = 5000;
    public bool SpotifyRememberAuth { get; set; } = true; // Store refresh token by default
        public bool ClearSpotifyOnExit { get; set; } = false; // Diagnostic: Clear cached tokens on app close
    
    // Search and download preferences
    public int SearchLengthToleranceSeconds { get; set; } = 3; // Allow +/- 3 seconds duration mismatch
    public bool FuzzyMatchEnabled { get; set; } = true; // Enable fuzzy matching for search results
    public int MaxSearchAttempts { get; set; } = 3; // Max progressive search attempts per track
    public bool AutoRetryFailedDownloads { get; set; } = true;
    public int MaxDownloadRetries { get; set; } = 2;
    public int PeerConnectFailFastSeconds { get; set; } = 10;
    public int TransferStallTimeoutSeconds { get; set; } = 60;
    /// <summary>
    /// The longest a track waits in a peer's queue (plan decision 2). Six hours: a waiting track no longer
    /// holds an active place (plan S9), and the longest successful wait in the 2026-12-21 test was 113 minutes.
    /// Replaces MaxQueueWaitTimeMinutes (30), set when waiting blocked a place.
    /// </summary>
    public int LongestPeerWaitMinutes { get; set; } = 360;
    // Brain 2.0 & Quality Guard
    public SearchPolicy SearchPolicy { get; set; } = SearchPolicy.QualityFirst(); // [NEW] The "Biggers App" Search Policy

    public bool EnableFuzzyNormalization { get; set; } = true; // Strip special chars, normalize feat.
    public bool EnableRelaxationStrategy { get; set; } = false; // Disabled by default — causes delays and fuzzy fallback
    public bool EnableVbrFraudDetection { get; set; } = true; // Upscale protection
    public int RelaxationTimeoutSeconds { get; set; } = 8; // Quality-first default: wait longer before relaxing strict lossless criteria
    public bool IsAutoEnrichEnabled { get; set; } = true; // Phase 8: Auto-Enrich on completion
    
    // Phase 10: Profile Persistence
    public string? RankingProfile { get; set; } = "Balanced"; // Persists "Quality First", "DJ Mode", etc.

    [Obsolete("Use SearchPolicy instead. Kept for migration stability.")]
    public ScoringWeights CustomWeights { get; set; } = ScoringWeights.Balanced; // DEPRECATED
    
    // Window state persistence
    public double WindowWidth { get; set; } = 1400;
    public double WindowHeight { get; set; } = 900;
    public double WindowX { get; set; } = double.NaN; // NaN means center
    public double WindowY { get; set; } = double.NaN;
    public bool WindowMaximized { get; set; } = false;

    // Dashboard layout persistence (three-column shell state)
    public double DashboardRightPanelWidth { get; set; } = 320; // Width of the right panel in pixels
    public bool DashboardIsNavigationCollapsed { get; set; } = false; // Whether the left navigation is collapsed
    public bool DashboardIsRightPanelOpen { get; set; } = true; // Whether the right panel is visible

    /// <summary>Width of the right-hand context panel (pixels), resizable by dragging its edge.</summary>
    public int ContextPanelWidth { get; set; } = 400;

    // Frequent Sources (privacy-first, local-only, opt-in)
    public bool EnableFrequentSources { get; set; } = false;
    public string FrequentSourcesStagingPath { get; set; } = string.Empty;

    // Library Management
    public List<string> LibraryRootPaths { get; set; } = new(); // Root directories to scan for music files
    public bool EnableFilePathResolution { get; set; } = true; // Enable automatic resolution of moved files
    public double FuzzyMatchThreshold { get; set; } = 0.70; // Minimum similarity score (0.0-1.0) for fuzzy matching
    
    // Gatekeeper
    /// <summary>
    /// Blocked people: Singularity doesn't download from them, and they get no search replies, no browsing and
    /// no downloads from this library. Saved as [Library] BlockedUsers.
    /// </summary>
    public List<string> BlacklistedUsers { get; set; } = new();
    /// <summary>Whether a Soulseek name is on the trusted list, which skips the download word check.</summary>
    public bool IsUserTrusted(string? username)
        => !string.IsNullOrWhiteSpace(username)
           && TrustedUsers.Any(t => string.Equals(t?.Trim(), username.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a Soulseek name is on the block list (names compare without case).</summary>
    public bool IsUserBlocked(string? username)
        => !string.IsNullOrWhiteSpace(username)
           && BlacklistedUsers.Any(b => string.Equals(b?.Trim(), username.Trim(), StringComparison.OrdinalIgnoreCase));
    
    // Library UI - Column Order Persistence
    public string LibraryColumnOrder { get; set; } = ""; // Comma-separated column IDs (empty = use default)
    public bool LibraryNavigationCollapsed { get; set; } = false; // Default expanded until user manually collapses
    public bool LibraryNavigationAutoHideEnabled { get; set; } = false; // Disabled by default: explicit user control only
    public int LibraryNavigationAutoHideActivationToggleCount { get; set; } = 3; // Require repeated manual collapses before hover behavior arms
    public bool UseNewPlaylistSurface { get; set; } = false; // Gate 1 rollout flag for ItemsRepeater library surface

    // Phase 8: Upgrade Scout (Self-Healing Library)
    public bool UpgradeScoutEnabled { get; set; } = false; // Background upgrading
    public int UpgradeMinBitrateThreshold { get; set; } = 320; // Upgrade everything below this
    public int UpgradeMinGainKbps { get; set; } = 128; // Only upgrade if gain is significant
    public bool UpgradeAutoQueueEnabled { get; set; } = false; // Auto-queue vs just notify

    // Phase 8: Dependency Management
    public bool IsFfmpegAvailable { get; set; } = false; // Updated on startup and manual checks
    public string FfmpegVersion { get; set; } = ""; // Detected version (e.g., "6.0.1")

    // Hyper-Drive: Adaptive lane autotuning
    public bool EnableAdaptiveLanes { get; set; } = true;
    public int MinAdaptiveDownloadLanes { get; set; } = 2;
    public int MaxAdaptiveDownloadLanes { get; set; } = 6;
    public int MinAdaptiveSearchLanes { get; set; } = 3;
    public int MaxAdaptiveSearchLanes { get; set; } = 8;
    public int MinThroughputFloorKbps { get; set; } = 20;
    // StallTimeoutSeconds: how long the heartbeat waits before declaring a DOWNLOADING (not Queued) transfer stalled.
    // 10s was far too aggressive — Soulseek peers often take 15-30s from accepting a slot to first byte.
    // 45s gives enough runway for the peer to start the stream while still catching genuine dead transfers.
    public int StallTimeoutSeconds { get; set; } = 45; // was 10

    // Automatic Downloads Strict Mode (Investigation & Hardening)
    // Opt-in, local-only hardening layer for exact-first, filtered-fallback automatic downloads
    // Implied-bitrate plausibility (issue #234): catches previews/truncated files that pass a flat floor.
    public int AutoDownloadLosslessMinImpliedKbps { get; set; } = 400;
    public int AutoDownloadLossyMinImpliedKbps { get; set; } = 96;
    public double AutoDownloadLossyDeclaredBitrateRatio { get; set; } = 0.6;
    public int AutoDownloadMinBitrateKbps { get; set; } = 320; // Conservative for fallback tier
    public int AutoDownloadMinMatchScore { get; set; } = 75; // Minimum score required to accept a candidate
    public bool AutoDownloadExactFirstOnly { get; set; } = false; // When true, reject all fuzzy/template matches
    public bool AutoDownloadAllowFuzzyFallback { get; set; } = false; // When false, strict misses do not fall back to legacy fuzzy discovery
    public int AutoDownloadDurationToleranceSeconds { get; set; } = 3; // Duration proximity tolerance for strict candidate filtering/scoring
    public int AutoDownloadMaxCandidatesToScore { get; set; } = 50; // Cap scoring to top 50 for determinism
    public string? AutoDownloadExcludedPhrases { get; set; } = "remix,cover,live,acoustic"; // Comma-separated phrases to exclude
    public bool AutoDownloadDiagnosticsEnabled { get; set; } = false; // Local-only diagnostic logging to PlaylistActivityLogEntity
    public bool EnableAutoDownloadStrictMode { get; set; } = false; // Disabled by default
    public int AutoDownloadInitialWaitMs { get; set; } = 4000; // Fast window: wait for fast peers (default 3-5s)
    public int AutoDownloadExtendedWaitMs { get; set; } = 20000; // Extended window: fallback search (default 20-30s)
    public List<string>? AutoDownloadAllowedExtensions { get; set; } = new() { "flac", "wav", "aiff", "aif", "ape", "alac" }; // Conservative defaults
    public long AutoDownloadMinFileSizeBytes { get; set; } = 1024 * 500; // 500 KB minimum (anti-stub)

    // Update check — a single unauthenticated GET to the public GitHub Releases API at most once
    // per CheckInterval, comparing tag_name against this build's own version. No telemetry, no
    // account/PII involved; opt-out toggle provided for consistency with this app's other
    // network-touching features.
    public bool EnableUpdateCheck { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; }
    public string? LastSeenUpdateVersion { get; set; } // Suppresses re-notifying for a version already shown

    // Waveform appearance — the RGB tri-band renderer/overlays already existed but had zero
    // user-facing settings (colors/overlays were compiled-in constants).
    public string WaveformPalette { get; set; } = "NeonRgb"; // "NeonRgb" or "ClassicRgb"
    public bool WaveformShowEnergyCurve { get; set; } = true;
    public bool WaveformShowVocalGhost { get; set; } = true;
    public float WaveformGain { get; set; } = 1.0f;

    public override string ToString()
    {
        return $"AppConfig(User={Username}, Port={ListenPort}, Downloads={DownloadDirectory})";
    }
}
