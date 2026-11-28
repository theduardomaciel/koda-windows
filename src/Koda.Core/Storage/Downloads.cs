using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Koda.Core.Storage;

/// <summary>
/// Songs the listener downloaded, and the work of fetching them: two at a time, in the order
/// asked, picked up again at the next launch when the app closed first. A song already held
/// whole from listening is downloaded at once, with nothing fetched.
///
/// Ported from KodaCore Downloads.swift. The Swift class is @MainActor; this one takes a lock,
/// so it may be called from any thread, and raises <see cref="Changed"/> (off the caller's
/// thread) whenever a song's state or the list changes.
/// </summary>
public sealed class Downloads : IDisposable
{
    public enum Phase
    {
        None,
        /// <summary>Asked for: waiting its turn, or for a connection.</summary>
        Waiting,
        Downloading,
        Downloaded,
    }

    /// <summary>A song's download: its phase and, while downloading, how much is here, 0 to 1.</summary>
    public readonly record struct State(Phase Phase, double Progress = 0)
    {
        public static readonly State None = new(Phase.None);
        public static readonly State Waiting = new(Phase.Waiting);
        public static readonly State Downloaded = new(Phase.Downloaded, 1);
    }

    private const int Parallel = 2;
    /// <summary>Bytes per request; a song takes a few.</summary>
    private const long Chunk = 1 << 20;
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LongestRetry = TimeSpan.FromMinutes(5);

    private readonly AudioStore _store;
    private readonly Func<string, CancellationToken, Task<ResolvedStream>> _resolve;
    private readonly Func<string, Task> _streamFailed;
    private readonly HttpClient _http;
    private readonly object _lock = new();
    private readonly object _groupSave = new();
    private readonly List<Song> _songs = [];
    private readonly List<DownloadGroup> _groups = [];
    private readonly Dictionary<string, State> _states = [];
    private readonly List<string> _queue = [];
    private readonly Dictionary<string, CancellationTokenSource> _running = [];
    private bool _disposed;

    /// <summary>A song's state or the list of downloads changed.</summary>
    public event Action? Changed;

    /// <summary>A download stopped for good and the listener should be told why.</summary>
    public event Action<string>? Problem;

    /// <summary>Where each lossless song's FLAC file is, by song id.</summary>
    private readonly string _losslessIndexFile = Path.Combine(DataPaths.FlacDirectory, "index.json");
    private readonly string _groupsFile;
    private readonly SemaphoreSlim _losslessSlots = new(Parallel);

    /// <param name="resolve">The song's stream (YouTubeMusic.StreamAsync).</param>
    /// <param name="streamFailed">Tell the resolver a URL was refused (YouTubeMusic.StreamFailedAsync).</param>
    /// <param name="handler">The transport; tests pass a recorded one.</param>
    public Downloads(AudioStore store, Func<string, CancellationToken, Task<ResolvedStream>> resolve,
        Func<string, Task> streamFailed, HttpMessageHandler? handler = null)
    {
        _store = store;
        _resolve = resolve;
        _streamFailed = streamFailed;
        _groupsFile = Path.Combine(store.StoreDirectory, "downloads.json");
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };

        foreach (var entry in store.Downloads)
        {
            if (entry.Song is not { } song) continue;
            _songs.Add(song);
            _states[song.Id] = entry.IsComplete ? State.Downloaded : State.Waiting;
            if (!entry.IsComplete) _queue.Add(song.Id);
        }

        // Restore the on-disk lossless file mapping.
        try
        {
            if (File.Exists(_losslessIndexFile))
            {
                var json = File.ReadAllText(_losslessIndexFile);
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    var p = prop.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(p)) _losslessFiles[prop.Name] = p!;
                }
            }
        }
        catch { }

        LoadGroups();
    }

    private void SaveLosslessIndex()
    {
        try
        {
            var obj = new System.Text.Json.Nodes.JsonObject();
            lock (_lock)
            {
                foreach (var (id, path) in _losslessFiles) obj[id] = path;
            }
            File.WriteAllText(_losslessIndexFile, obj.ToJsonString());
        }
        catch { }
    }

    /// <summary>Start fetching what the last session left unfinished.</summary>
    public void Start()
    {
        lock (_lock) Pump();
    }

    // MARK: Reading

    /// <summary>Downloaded songs and those on their way, most recently added first.</summary>
    public Song[] Songs { get { lock (_lock) return [.. _songs]; } }

    /// <summary>Downloaded albums and playlists, most recently downloaded first.</summary>
    public DownloadGroup[] Groups
    {
        get
        {
            lock (_lock)
            {
                return [.. _groups.OrderByDescending(g => g.Added)];
            }
        }
    }

    public DownloadGroup? Group(string id)
    {
        lock (_lock) return _groups.FirstOrDefault(g => g.Id == id);
    }

    /// <summary>The songs of a collection that are still here, downloaded or on their way.</summary>
    public Song[] SongsOf(DownloadGroup group)
    {
        lock (_lock) return [.. group.Songs.Where(s => _states.ContainsKey(s.Id))];
    }

    /// <summary>The songs that belong to a downloaded collection, for keeping them out of the
    /// page's standalone song list.</summary>
    public HashSet<string> GroupedSongIds
    {
        get
        {
            lock (_lock)
            {
                return _groups.SelectMany(g => g.Songs).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            }
        }
    }

    /// <summary>The room these songs take here, downloads' FLAC files included.</summary>
    public long BytesOf(IEnumerable<Song> songs)
    {
        var total = 0L;
        foreach (var song in songs)
        {
            total += _store.GetEntry(song.Id)?.Bytes ?? 0;
            string? path;
            lock (_lock)
            {
                _losslessFiles.TryGetValue(song.Id, out path);
            }

            if (path is not null)
            {
                try { total += new FileInfo(path).Length; } catch { }
            }
        }

        return total;
    }

    /// <summary>Keep a collection already downloaded whole as a card, without fetching anything.
    /// An album or playlist page knows its full song list, so downloads made before cards
    /// existed gain theirs when the page is opened.</summary>
    public void Remember(DownloadGroup group)
    {
        if (group.Songs.Length == 0) return;
        AddToGroup(group);
        RaiseChanged();
    }

    /// <summary>Keep the cover a collection's page just returned. A saved playlist can carry an
    /// expired signed link; the page's fresh image replaces it for the card and its offline view.</summary>
    public void RefreshGroupArtwork(string id, Artwork? artwork)
    {
        if (artwork is null) return;
        lock (_lock)
        {
            var index = _groups.FindIndex(g => g.Id == id);
            if (index < 0 || _groups[index].Artwork == artwork) return;
            _groups[index] = _groups[index] with { Artwork = artwork };
        }

        SaveGroups();
        RaiseChanged();
    }

    private readonly Dictionary<string, string> _losslessFiles = [];
    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    /// <summary>Space the downloads take on disk.</summary>
    public long Bytes
    {
        get
        {
            var total = _store.DownloadBytes;
            lock (_lock)
            {
                foreach (var path in _losslessFiles.Values)
                {
                    try { total += new FileInfo(path).Length; } catch { }
                }
            }
            return total;
        }
    }

    public State StateOf(Song song)
    {
        lock (_lock) return _states.GetValueOrDefault(song.Id, State.None);
    }

    /// <summary>An album's or playlist's: downloaded when every song is, downloading while any is
    /// on its way, with the share of the whole that is here.</summary>
    public State StateOf(IReadOnlyCollection<Song> songs)
    {
        if (songs.Count == 0) return State.None;
        var here = 0.0;
        var onTheWay = false;
        lock (_lock)
        {
            foreach (var song in songs)
            {
                var state = _states.GetValueOrDefault(song.Id, State.None);
                switch (state.Phase)
                {
                    case Phase.Waiting:
                        onTheWay = true;
                        break;
                    case Phase.Downloading:
                        onTheWay = true;
                        here += state.Progress;
                        break;
                    case Phase.Downloaded:
                        here += 1;
                        break;
                }
            }
        }

        if (here >= songs.Count) return State.Downloaded;
        return onTheWay ? new State(Phase.Downloading, here / songs.Count) : State.None;
    }

    /// <summary>How many of these songs are here whole, and how many are still on their way.</summary>
    public (int Downloaded, int OnTheWay) CountsOf(IReadOnlyCollection<Song> songs)
    {
        var downloaded = 0;
        var onTheWay = 0;
        lock (_lock)
        {
            foreach (var song in songs)
            {
                switch (_states.GetValueOrDefault(song.Id, State.None).Phase)
                {
                    case Phase.Downloaded:
                        downloaded++;
                        break;
                    case Phase.Waiting:
                    case Phase.Downloading:
                        onTheWay++;
                        break;
                }
            }
        }

        return (downloaded, onTheWay);
    }

    // MARK: Changing

    public void Download(IEnumerable<Song> songs, DownloadGroup? group = null)
    {
        var fresh = Distinct(songs);
        if (fresh.Length == 0) return;

        // The collection is remembered at once, even when every song is already here: the
        // Downloads page shows it as an album or playlist, not only as loose songs.
        if (group is not null)
        {
            AddToGroup(group with { Songs = fresh });
        }

        // Lossless download from the listener's server when they have set one up.
        if (Settings.Current.UsesLosslessServer)
        {
            foreach (var song in fresh)
            {
                _ = Task.Run(() => DownloadLosslessAsync(song));
            }
            return;
        }

        lock (_lock)
        {
            var newSongs = fresh.Where(s => _states.GetValueOrDefault(s.Id, State.None).Phase == Phase.None).ToArray();
            if (newSongs.Length == 0) return;
            _store.MarkDownloaded(newSongs, DateTimeOffset.UtcNow);
            foreach (var song in newSongs) _states[song.Id] = State.Waiting;
            _songs.InsertRange(0, newSongs);
            _queue.AddRange(newSongs.Select(s => s.Id));
            Pump();
        }

        RaiseChanged();
    }

    /// <summary>Songs in the order asked, one of each.</summary>
    private static Song[] Distinct(IEnumerable<Song> songs)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return [.. songs.Where(song => seen.Add(song.Id))];
    }

    /// <summary>Record or update the collection a download belongs to, songs in their order.</summary>
    private void AddToGroup(DownloadGroup group)
    {
        lock (_lock)
        {
            var index = _groups.FindIndex(g => g.Id == group.Id);
            if (index < 0)
            {
                _groups.Add(group with { Added = DateTimeOffset.UtcNow });
            }
            else
            {
                var held = _groups[index];
                var songs = Distinct(group.Songs.Concat(held.Songs)).ToArray();
                _groups[index] = group with
                {
                    Songs = songs,
                    Added = held.Added,
                    Subtitle = group.Subtitle ?? held.Subtitle,
                    Artwork = group.Artwork ?? held.Artwork,
                };
            }
        }

        SaveGroups();
    }

    // MARK: Groups on disk

    /// <summary>Restore the albums and playlists the last session downloaded. A group whose
    /// songs have all gone is dropped; the audio store is the truth about what is here.</summary>
    private void LoadGroups()
    {
        try
        {
            if (!File.Exists(_groupsFile))
            {
                return;
            }

            var groups = JsonSerializer.Deserialize<DownloadGroup[]>(File.ReadAllText(_groupsFile));
            if (groups is null)
            {
                return;
            }

            lock (_lock)
            {
                _groups.AddRange(groups.Where(g =>
                    !string.IsNullOrEmpty(g.Id) && g.Songs is { Length: > 0 }));
                PruneGroups();
            }
        }
        catch
        {
            // A damaged group index costs the cards, never the downloads themselves.
        }
    }

    /// <summary>Called with the lock held: drop collections whose every song has left.</summary>
    private bool PruneGroups() =>
        _groups.RemoveAll(g => !g.Songs.Any(s => _states.ContainsKey(s.Id))) > 0;

    /// <summary>Write the groups now: the file is small and their order matters.</summary>
    private void SaveGroups()
    {
        DownloadGroup[] groups;
        lock (_lock)
        {
            groups = [.. _groups];
        }

        lock (_groupSave)
        {
            try
            {
                var directory = Path.GetDirectoryName(_groupsFile);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                var temp = $"{_groupsFile}.{Environment.ProcessId}.tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(groups));
                File.Move(temp, _groupsFile, overwrite: true);
            }
            catch
            {
                // The previous good file persists; downloads do not depend on it.
            }
        }
    }

    private async Task DownloadLosslessAsync(Song song)
    {
        // Already on its way or here.
        lock (_lock)
        {
            if (_states.GetValueOrDefault(song.Id, State.None).Phase != Phase.None) return;
            _states[song.Id] = State.Waiting;
            if (!_songs.Any(s => s.Id == song.Id)) _songs.Insert(0, song);
        }
        _store.MarkDownloaded(new[] { song }, DateTimeOffset.UtcNow);
        RaiseChanged();

        var cancel = new CancellationTokenSource();
        lock (_lock) { _running[song.Id] = cancel; }

        LosslessServer? server = null;
        string? path = null;
        var kept = false;
        var holdsSlot = false;
        try
        {
            // An album at a time would open dozens of downloads at once: take turns.
            await _losslessSlots.WaitAsync(cancel.Token).ConfigureAwait(false);
            holdsSlot = true;

            server = new LosslessServer(Settings.Current.LosslessServerUrl!, Settings.Current.LosslessServerSecret);
            var results = await server.SearchAsync($"{song.Title} {song.ArtistLine}", "hi_res_lossless", cancel.Token)
                .ConfigureAwait(false);
            if (results.Count == 0)
            {
                Forget(song.Id);
                return;
            }

            // The closest title, by the same artist where the server says who it is.
            var match = results.FirstOrDefault(r =>
                    r.Title.Contains(song.Title, StringComparison.OrdinalIgnoreCase)
                    && song.ArtistLine.Contains(r.Artist, StringComparison.OrdinalIgnoreCase))
                ?? results.FirstOrDefault(r => r.Title.Contains(song.Title, StringComparison.OrdinalIgnoreCase))
                ?? results[0];

            _store.BeginUse(song.Id);
            try
            {
                // A dedicated folder for lossless files, named after the song.
                var baseName = SanitizeFileName(string.IsNullOrWhiteSpace(song.ArtistLine)
                    ? song.Title
                    : $"{song.ArtistLine} - {song.Title}");
                path = UniquePath(DataPaths.FlacDirectory, baseName, ".flac");

                // Reported in place, not posted: a late report must not undo Downloaded.
                var progress = new InlineProgress(p => SetState(song.Id, new State(Phase.Downloading, p)));
                await server.DownloadAsync(match.Id, path, progress, cancel.Token).ConfigureAwait(false);

                // Read before Prepare: Prepare discards the file when the length changes.
                var data = await File.ReadAllBytesAsync(path, cancel.Token).ConfigureAwait(false);
                var stream = new ResolvedStream(song.Id, new Uri(path),
                    "Koda-Lossless/1.0", 0, data.LongLength, song.Duration, null, null);

                _store.Prepare(stream, song);
                _store.Write(data, 0, song.Id);

                lock (_lock)
                {
                    // Removed while the last bytes came: the file goes with it.
                    if (_states.ContainsKey(song.Id))
                    {
                        _states[song.Id] = State.Downloaded;
                        _losslessFiles[song.Id] = path;
                        kept = true;
                    }
                }

                if (kept)
                {
                    SaveLosslessIndex();
                    RaiseChanged();
                }
            }
            finally
            {
                _store.EndUse(song.Id);
            }
        }
        catch (OperationCanceledException)
        {
            // Removed while downloading: Remove() has already let go of the song.
        }
        catch (Exception error)
        {
            // The server refused, or the file did not arrive whole: the song is not downloaded.
            Forget(song.Id);
            if (IsDiskFull(error))
            {
                ReportProblem($"“{song.Title}” couldn't be downloaded: the drive is full.");
            }
        }
        finally
        {
            if (holdsSlot) _losslessSlots.Release();
            if (!kept && path is not null)
            {
                try { File.Delete(path); } catch { }
            }

            server?.Dispose();
            cancel.Dispose();
            lock (_lock)
            {
                if (_running.TryGetValue(song.Id, out var current) && current == cancel) _running.Remove(song.Id);
            }
        }
    }

    /// <summary>Drops a lossless download that did not happen, here and in the store.</summary>
    private void Forget(string id)
    {
        bool pruned;
        lock (_lock)
        {
            _states.Remove(id);
            _songs.RemoveAll(s => s.Id == id);
            _losslessFiles.Remove(id);
            pruned = PruneGroups();
        }

        SaveLosslessIndex();
        if (pruned) SaveGroups();
        _store.RemoveDownloads([id]);
        RaiseChanged();
    }

    /// <summary>Progress reported on the reporting thread, in order.</summary>
    private sealed class InlineProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    public void Remove(IEnumerable<Song> songs)
    {
        var ids = songs.Select(s => s.Id).ToHashSet();
        bool pruned;
        lock (_lock)
        {
            foreach (var id in ids)
            {
                if (_running.Remove(id, out var running)) running.Cancel();
                _states.Remove(id);
            }

            _queue.RemoveAll(ids.Contains);
            _songs.RemoveAll(s => ids.Contains(s.Id));
            foreach (var id in ids)
            {
                if (_losslessFiles.Remove(id, out var path))
                {
                    try { File.Delete(path); } catch { }
                }
            }
            SaveLosslessIndex();
            pruned = PruneGroups();
            _store.RemoveDownloads([.. ids]);
            Pump();
        }

        if (pruned) SaveGroups();
        RaiseChanged();
    }

    public void RemoveAll() => Remove(Songs);

    // MARK: Fetching

    /// <summary>Called with the lock held: start downloads until two are running.</summary>
    private void Pump()
    {
        while (!_disposed && _running.Count < Parallel && _queue.Count > 0)
        {
            var id = _queue[0];
            _queue.RemoveAt(0);
            if (_songs.Find(s => s.Id == id) is not { } song) continue;
            var cancel = new CancellationTokenSource();
            _running[id] = cancel;
            _ = Task.Run(async () =>
            {
                try
                {
                    await FetchAsync(song, cancel.Token).ConfigureAwait(false);
                }
                finally
                {
                    lock (_lock)
                    {
                        if (_running.TryGetValue(id, out var current) && current == cancel) _running.Remove(id);
                        Pump();
                    }

                    cancel.Dispose();
                }
            });
        }
    }

    private async Task FetchAsync(Song song, CancellationToken cancellation)
    {
        var id = song.Id;
        _store.BeginUse(id);
        try
        {
            var refreshedUrl = false;
            var delay = FirstRetry;
            while (!cancellation.IsCancellationRequested)
            {
                if (_store.GetEntry(id)?.IsComplete == true) break;
                try
                {
                    var stream = await _resolve(id, cancellation).ConfigureAwait(false);
                    _store.Prepare(stream, song);
                    // Without its length the file can't be laid out; a later answer may have it.
                    if (stream.ContentLength is null) throw MusicException.Network("no content length");
                    SetState(id, new State(Phase.Downloading, Progress(id)));
                    await FillAsync(id, stream, cancellation).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    return;
                }
                catch (MusicException error) when (error.Kind == MusicException.Reason.Unplayable)
                {
                    // A verdict on the video: it can never be downloaded.
                    Remove([song]);
                    return;
                }
                catch (Exception error)
                {
                    if (cancellation.IsCancellationRequested) return;
                    if (IsDiskFull(error))
                    {
                        // Filling the drive will not fix itself by waiting: drop the download
                        // and say so, instead of retrying it forever.
                        Forget(id);
                        _store.Discard(id);
                        ReportProblem($"“{song.Title}” couldn't be downloaded: the drive is full.");
                        return;
                    }

                    if (!refreshedUrl && error is RefusedException)
                    {
                        // googlevideo refused the URL: one fresh one, at once.
                        refreshedUrl = true;
                        await _streamFailed(id).ConfigureAwait(false);
                        continue;
                    }

                    // Offline or refused: wait its turn again a little later, longer each time.
                    SetState(id, State.Waiting);
                    try
                    {
                        await Task.Delay(delay, cancellation).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, LongestRetry.Ticks));
                }
            }

            if (cancellation.IsCancellationRequested) return;
            lock (_lock)
            {
                if (!_states.ContainsKey(id)) return; // removed meanwhile
                _states[id] = State.Downloaded;
            }

            RaiseChanged();
        }
        finally
        {
            _store.EndUse(id);
        }
    }

    /// <summary>googlevideo said no to the URL itself.</summary>
    private sealed class RefusedException(HttpStatusCode status) : IOException($"googlevideo refused the download ({(int)status})");

    /// <summary>A write failed because the drive has no room left.</summary>
    private static bool IsDiskFull(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            // ERROR_HANDLE_DISK_FULL (39) and ERROR_DISK_FULL (112).
            if ((current.HResult & 0xFFFF) is 0x27 or 0x70)
            {
                return true;
            }
        }

        return false;
    }

    private void ReportProblem(string message)
    {
        try
        {
            Problem?.Invoke(message);
        }
        catch (Exception)
        {
            // A listener that throws must not stop the rest of the queue.
        }
    }

    /// <summary>Fetch the song's missing bytes a chunk at a time and write each to its file.</summary>
    private async Task FillAsync(string id, ResolvedStream stream, CancellationToken cancellation)
    {
        while (_store.FirstGap(id) is { } gap)
        {
            cancellation.ThrowIfCancellationRequested();
            var end = Math.Min(gap.Upper, gap.Lower + Chunk);
            using var request = new HttpRequestMessage(HttpMethod.Get, stream.Url);
            request.Headers.TryAddWithoutValidation("Range", $"bytes={gap.Lower}-{end - 1}");
            request.Headers.TryAddWithoutValidation("User-Agent", stream.UserAgent);
            using var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false);
            // 200: the range was ignored and this is the whole file.
            if (response.StatusCode is not (HttpStatusCode.PartialContent or HttpStatusCode.OK))
            {
                throw new RefusedException(response.StatusCode);
            }

            var data = await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
            if (data.Length == 0) throw new RefusedException(response.StatusCode);
            _store.Write(data, response.StatusCode == HttpStatusCode.OK ? 0 : gap.Lower, id);
            SetState(id, new State(Phase.Downloading, Progress(id)));
        }
    }

    private double Progress(string id) =>
        _store.GetEntry(id) is { ContentLength: { } length } entry && length > 0
            ? Math.Min(1, (double)entry.Bytes / length)
            : 0;

    private void SetState(string id, State state)
    {
        lock (_lock)
        {
            if (!_states.ContainsKey(id)) return; // removed meanwhile
            _states[id] = state;
        }

        RaiseChanged();
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception)
        {
            // A listener that throws must not stop a download.
        }
    }

    private static string SanitizeFileName(string name)
    {
        var cleaned = new string(name.Select(c => InvalidFileNameChars.Contains(c) ? '_' : c).ToArray()).Trim();
        // Collapse whitespace and trim trailing dots/spaces (Windows).
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s+", " ");
        cleaned = cleaned.TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = "download";
        // Keep paths short-ish.
        if (cleaned.Length > 120) cleaned = cleaned[..120].TrimEnd('.', ' ');
        return cleaned;
    }

    private static string UniquePath(string directory, string baseName, string extension)
    {
        var path = Path.Combine(directory, baseName + extension);
        if (!File.Exists(path)) return path;
        for (var i = 1; i < 1000; i++)
        {
            path = Path.Combine(directory, $"{baseName} ({i}){extension}");
            if (!File.Exists(path)) return path;
        }
        return Path.Combine(directory, $"{baseName} ({Guid.NewGuid():N}){extension}");
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            foreach (var running in _running.Values) running.Cancel();
        }

        _http.Dispose();
    }
}
