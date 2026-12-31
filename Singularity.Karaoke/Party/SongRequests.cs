using System.Text.Json;
using System.Text.Json.Serialization;
using Singularity.Karaoke.Library;

namespace Singularity.Karaoke.Party;

[JsonConverter(typeof(JsonStringEnumConverter<SongRequestState>))]
public enum SongRequestState
{
    /// <summary>Being looked for, downloaded or made.</summary>
    Open,
    Ready,
    Failed,
}

/// <summary>A song a guest asked for that the collection didn't have.</summary>
/// <param name="SongKey">What identifies the song (<see cref="SongClusters.KeyOf"/>).</param>
/// <param name="Device">The phone that asked: a random id it made for itself, so it can tell which requests are its own.</param>
public sealed record SongRequest(Guid Id, string SongKey, string Artist, string Title, string Singer, string Device,
    DateTime RequestedUtc, SongRequestState State = SongRequestState.Open, DateTime? FinishedUtc = null);

/// <summary>
/// The songs guests asked for from their phones, and whether they have arrived. A phone (or a name) may have
/// <see cref="MaxOpenPerGuest"/> requests under way and the whole room <see cref="MaxOpen"/>, so the downloads stay
/// manageable. Requests are forgotten after a day. Kept in a file, so a restart doesn't lose them. Thread-safe.
/// </summary>
public sealed class SongRequests
{
    public const int MaxOpenPerGuest = 3;
    public const int MaxOpen = 20;
    public const int MaxTextLength = 100;
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(1);

    private readonly object _lock = new();
    private readonly List<SongRequest> _items = new();
    private readonly string? _path;

    /// <param name="path">Where the requests are kept; null keeps them in memory only.</param>
    public SongRequests(string? path = null)
    {
        _path = path;
        Load();
    }

    /// <summary>Raised after every change, on whatever thread made it.</summary>
    public event Action? Changed;

    /// <summary>The requests of the last day, oldest first.</summary>
    public IReadOnlyList<SongRequest> Items
    {
        get
        {
            lock (_lock)
            {
                Prune();
                return _items.ToList();
            }
        }
    }

    /// <summary>Why this guest can't ask for this song now, or null when they can.</summary>
    public string? Refusal(string artist, string title, string singer, string device)
    {
        singer = PartyQueue.CleanName(singer);
        if (singer.Length == 0) return "Type your name first.";
        artist = CleanText(artist);
        title = CleanText(title);
        if (!artist.Any(char.IsLetterOrDigit) || !title.Any(char.IsLetterOrDigit)) return "Type both the artist and the title.";
        var key = SongClusters.KeyOf(artist, title);
        lock (_lock)
        {
            Prune();
            var open = _items.Where(r => r.State == SongRequestState.Open).ToList();
            var mine = open.Where(r => r.Device == device || string.Equals(r.Singer, singer, StringComparison.OrdinalIgnoreCase)).ToList();
            if (mine.Any(r => r.SongKey == key)) return $"{title} is already on its way.";
            if (mine.Count >= MaxOpenPerGuest) return $"You already have {MaxOpenPerGuest} requests on their way. Wait for one first.";
            if (open.Count >= MaxOpen) return "There are a lot of requests already. Try again later.";
        }
        return null;
    }

    /// <summary>Adds a request; returns why not when it can't be added. Asking again for one that failed replaces it.</summary>
    public (SongRequest? Added, string? Refused) Add(string artist, string title, string singer, string device)
    {
        SongRequest added;
        lock (_lock)
        {
            if (Refusal(artist, title, singer, device) is { } refused) return (null, refused);
            artist = CleanText(artist);
            title = CleanText(title);
            added = new SongRequest(Guid.NewGuid(), SongClusters.KeyOf(artist, title), artist, title, PartyQueue.CleanName(singer), device, DateTime.UtcNow);
            _items.RemoveAll(r => r.SongKey == added.SongKey && r.Device == device);
            _items.Add(added);
            Save();
        }
        Changed?.Invoke();
        return (added, null);
    }

    /// <summary>The song arrived, or couldn't be found or made: for everyone who asked for it. A failed one can still arrive.</summary>
    public void Finish(string songKey, bool ready)
    {
        bool changed = false;
        lock (_lock)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                var r = _items[i];
                if (r.SongKey != songKey || r.State == SongRequestState.Ready || (!ready && r.State == SongRequestState.Failed)) continue;
                _items[i] = r with { State = ready ? SongRequestState.Ready : SongRequestState.Failed, FinishedUtc = DateTime.UtcNow };
                changed = true;
            }
            if (changed) Save();
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>An artist or title as typed on a phone: one line, trimmed, at most <see cref="MaxTextLength"/> characters.</summary>
    public static string CleanText(string? text)
    {
        var clean = new string((text ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return clean.Length > MaxTextLength ? clean[..MaxTextLength].TrimEnd() : clean;
    }

    private void Prune() => _items.RemoveAll(r => DateTime.UtcNow - r.RequestedUtc > KeptFor);

    private void Load()
    {
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            if (JsonSerializer.Deserialize<List<SongRequest>>(File.ReadAllText(_path)) is { } items) _items.AddRange(items);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged file starts an empty list.
        }
    }

    private void Save()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_items));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The requests still work in memory.
        }
    }
}
