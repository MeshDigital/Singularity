using System;
using System.Threading;
using Singularity.Models;
using Singularity.Services.Downloads;

namespace Singularity.Services.Models;

/// <summary>
/// Internal state tracking context for a download managed by DownloadManager.
/// Replaces the use of PlaylistTrackViewModel within the service layer.
/// </summary>
public class DownloadContext
{
    public PlaylistTrack Model { get; }
    public string CorrelationId { get; set; }
    public CancellationTokenSource CancellationTokenSource { get; set; } = new();
    
    // Transient State
    public PlaylistTrackState State { get; set; } = PlaylistTrackState.Pending;
    public double Progress { get; set; }
    public string GlobalId => Model.TrackUniqueHash;
    public string? ErrorMessage { get; set; }
    
    // Industrial Prep Helper Properties
    public string ArtistName => Model.Artist;
    public string TrackTitle => Model.Title;

    // Phase 3B: Peer Blacklisting for Health Monitor
    public HashSet<string> BlacklistedUsers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? CurrentUsername { get; set; } // Track active peer for Health Monitor
    public ActiveTransferRegistry.TransferKey? ActiveTransferKey { get; set; }

    /// <summary>This run's active place; given back while the track waits in a peer's queue.</summary>
    public ActivePlace? Place { get; set; }

    /// <summary>Waiting in a peer's queue without holding an active place.</summary>
    public bool IsWaitingForPeer => State == PlaylistTrackState.Queued && Place is { IsHeld: false };

    /// <summary>Where this track's .part file is, once a download has started.</summary>
    public string? PartFilePath { get; set; }

    /// <summary>The next run deletes the .part and starts from 0. Deleting it here could hit a file still being written.</summary>
    public bool DiscardPartFile { get; set; }

    /// <summary>Ends the running transfer as stalled, so the track can go on with another peer.</summary>
    internal Action<string>? DropCurrentPeer { get; set; }

    /// <summary>A worker is searching or downloading this track right now: nothing else may start or repair it.</summary>
    public bool IsInProgress => Volatile.Read(ref _runs) > 0;
    private int _runs;
    internal void EnterRun() => Interlocked.Increment(ref _runs);
    internal void LeaveRun() => Interlocked.Decrement(ref _runs);

    /// <summary>
    /// Set before a run is cancelled to start the track over (retry, another source). The run then ends without
    /// touching the new state; it used to overwrite it with Cancelled, and the track was never tried again.
    /// </summary>
    public bool RequeueRequested { get => _requeueRequested; set => _requeueRequested = value; }
    private volatile bool _requeueRequested;

    public Track? HedgeMatch { get; set; }
    public Track? OverrideCandidate { get; set; }
    public bool HedgeAttempted { get; set; }

    // Phase 2.5: Resumable Download Tracking
    public long TotalBytes { get; set; }        // Remote file size
    
    // Phase 2A: Thread-safe progress tracking (Interlocked for atomic updates)
    private long _bytesReceived;
    public long BytesReceived 
    { 
        get => Interlocked.Read(ref _bytesReceived);
        set => Interlocked.Exchange(ref _bytesReceived, value);
    }
    
    public bool IsResuming { get; set; }        // UI/Log feedback for "Resuming" vs "Downloading"
    
    // Phase 0.3: Health Metrics
    public long CurrentSpeed { get; set; }      // Bytes per second
    public int StallCount { get; set; }         // Consecutive stalled ticks
    public DateTime? LastIntervention { get; set; } // When did the Health Monitor last kick in?

    // Phase 9: Hedged Resilience - Stall Detection
    public DateTime? LastSpeedUpdate { get; set; }
    public DateTime? StallStartTime { get; set; }
    public bool IsStalled { get; set; }

    // Phase 3A: Finalization Guard (prevents heartbeat race conditions)
    // 0 = false, 1 = true
    private int _isFinalizing; 
    public bool IsFinalizing 
    {
        get => Interlocked.CompareExchange(ref _isFinalizing, 0, 0) == 1;
        set => Interlocked.Exchange(ref _isFinalizing, value ? 1 : 0);
    }

    // Reliability (Phase 7: DJ's Studio)
    public int RetryCount { get; set; }
    public DateTime? NextRetryTime { get; set; }

    // Slot-gated retry: the track is ineligible for re-selection until the scheduler has
    // dispatched at least this many tracks since the failure.  This ensures a failed track
    // waits for all currently-pending tracks to have at least one attempt before it competes
    // again, rather than immediately re-joining the front of the queue.
    public long? RetryAfterSlot { get; set; }
    
    // Phase: Download Failure Diagnostics
    public DownloadFailureReason? FailureReason { get; set; }
    public List<SearchAttemptLog> SearchAttempts { get; set; } = new();
    public string? DetailedFailureMessage { get; set; }
    public string? StalledReason { get; set; } // [NEW] Overhaul Phase
    public bool IsVip { get; set; } // [NEW] Overhaul Phase: prioritizes queue selection
    public DateTime? SearchStartedAt { get; set; } // Phase 10
    
    // Issue #9: State lifecycle tracking for stale queue sweeper
    public DateTime LastStateChangeTime { get; set; } = DateTime.UtcNow; // Tracks when current state was entered

    /// <summary>Our place in the queue of the peer we wait for (RemoteQueueWatch); -1 when it never told us.</summary>
    public int CurrentQueuePosition { get; set; } = -1;

    public DownloadContext(PlaylistTrack model)
    {
        Model = model;
        CorrelationId = Guid.NewGuid().ToString("N");
        SearchStartedAt = model.SearchStartedAt;
        
        // Map initial state from persistence
        if (model.Status == TrackStatus.Downloaded)
        {
            State = PlaylistTrackState.Completed;
            Progress = 100;
        }
    }

    public bool IsActive => State == PlaylistTrackState.Searching || 
                           State == PlaylistTrackState.Downloading || 
                           State == PlaylistTrackState.Queued;
}
