using System.Net;
using System.Net.Http.Headers;
using Koda.Core.Storage;

namespace Koda.Core.Tests;

/// <summary>
/// Downloads: fetched a chunk at a time into the audio store, kept through relaunches, and let
/// go when the video can never play.
/// </summary>
public class DownloadsTests
{
    private const int Length = (1 << 20) + 4096; // just over one chunk, so two requests

    private static Song Song(string id) => new(id, $"Song {id}", "Artist", [], null, 120, null, false, null);

    private static ResolvedStream Stream(string id) =>
        new(id, new Uri($"https://example.invalid/{id}"), "test-agent", 140, Length, 120, null, null);

    [Fact]
    public async Task ASongIsFetchedWholeAndKept()
    {
        var store = new AudioStore(Path.Combine(Fixtures.Scratch, $"downloads-{Guid.NewGuid():N}"));
        var server = new RangedServer();
        using var downloads = new Downloads(store, (id, _) => Task.FromResult(Stream(id)), _ => Task.CompletedTask, server);
        var song = Song("song0000001");

        downloads.Download([song]);
        await WaitAsync(() => downloads.StateOf(song).Phase == Downloads.Phase.Downloaded);

        Assert.Equal(Downloads.Phase.Downloaded, downloads.StateOf(song).Phase);
        Assert.True(store.GetEntry(song.Id)!.IsComplete);
        Assert.True(store.GetEntry(song.Id)!.IsDownload);
        Assert.Equal(2, server.Requests);
        Assert.NotNull(store.CompleteStream(song.Id));
        Assert.Equal([song], downloads.Songs);
    }

    [Fact]
    public async Task ACollectionReportsTheShareThatIsHere()
    {
        var store = new AudioStore(Path.Combine(Fixtures.Scratch, $"downloads-share-{Guid.NewGuid():N}"));
        using var downloads = new Downloads(store, (id, _) => Task.FromResult(Stream(id)), _ => Task.CompletedTask, new RangedServer());
        var here = Song("song0000002");
        var notAsked = Song("song0000003");

        downloads.Download([here]);
        await WaitAsync(() => downloads.StateOf(here).Phase == Downloads.Phase.Downloaded);

        var state = downloads.StateOf([here, notAsked]);
        Assert.Equal(Downloads.Phase.None, state.Phase); // one of two, nothing on its way
        Assert.Equal(Downloads.Phase.Downloaded, downloads.StateOf([here]).Phase);
    }

    [Fact]
    public async Task AnUnplayableVideoIsLetGo()
    {
        var store = new AudioStore(Path.Combine(Fixtures.Scratch, $"downloads-gone-{Guid.NewGuid():N}"));
        using var downloads = new Downloads(store,
            (_, _) => Task.FromException<ResolvedStream>(MusicException.Unplayable("removed")),
            _ => Task.CompletedTask, new RangedServer());
        var song = Song("song0000004");

        downloads.Download([song]);
        await WaitAsync(() => downloads.Songs.Length == 0);

        Assert.Empty(downloads.Songs);
        Assert.Equal(Downloads.Phase.None, downloads.StateOf(song).Phase);
    }

    [Fact]
    public async Task AnUnfinishedDownloadCarriesOnAtTheNextLaunch()
    {
        var directory = Path.Combine(Fixtures.Scratch, $"downloads-later-{Guid.NewGuid():N}");
        var song = Song("song0000005");
        var first = new AudioStore(directory);
        first.MarkDownloaded([song], DateTimeOffset.UtcNow);
        first.Flush();

        var store = new AudioStore(directory);
        using var downloads = new Downloads(store, (id, _) => Task.FromResult(Stream(id)), _ => Task.CompletedTask, new RangedServer());
        Assert.Equal(Downloads.Phase.Waiting, downloads.StateOf(song).Phase);

        downloads.Start();
        await WaitAsync(() => downloads.StateOf(song).Phase == Downloads.Phase.Downloaded);
        Assert.Equal(Downloads.Phase.Downloaded, downloads.StateOf(song).Phase);
    }

    [Fact]
    public async Task ACollectionIsKeptAsACardAroundItsSongs()
    {
        var directory = Path.Combine(Fixtures.Scratch, $"downloads-group-{Guid.NewGuid():N}");
        var first = Song("song0000011");
        var second = Song("song0000012");
        var art = new Artwork(new Uri("https://example.invalid/cover.jpg"));
        var group = new DownloadGroup("album:test", DownloadGroupKind.Album, "An Album", "Artist", art,
            [first, second], DateTimeOffset.UtcNow);
        var store = new AudioStore(directory);

        using (var downloads = new Downloads(store,
                   (id, _) => Task.FromResult(Stream(id)), _ => Task.CompletedTask, new RangedServer()))
        {
            downloads.Download([first, second], group);
            await WaitAsync(() => downloads.StateOf([first, second]).Phase == Downloads.Phase.Downloaded);

            var held = Assert.Single(downloads.Groups);
            Assert.Equal("album:test", held.Id);
            Assert.Equal("An Album", held.Title);
            Assert.Equal(2, held.Songs.Length);
            Assert.Equal(Downloads.Phase.Downloaded, downloads.StateOf(held.Songs).Phase);

            // One song leaving keeps the card: its count says what is still here, and the group
            // still remembers the whole collection for "Download rest".
            downloads.Remove([first]);
            var left = Assert.Single(downloads.Groups);
            Assert.Single(downloads.SongsOf(left));
            Assert.Equal(2, left.Songs.Length);
        }

        store.Flush();
        using var reopened = new Downloads(new AudioStore(directory),
            (id, _) => Task.FromResult(Stream(id)), _ => Task.CompletedTask, new RangedServer());
        var reloaded = Assert.Single(reopened.Groups);
        Assert.Equal("album:test", reloaded.Id);
        Assert.Equal(art, reloaded.Artwork);
        Assert.Single(reopened.SongsOf(reloaded));

        // The last song leaving drops the card with it.
        reopened.Remove(reloaded.Songs);
        Assert.Empty(reopened.Groups);
    }

    [Fact]
    public async Task RedownloadingACollectionKeepsItAndItsOrder()
    {
        var store = new AudioStore(Path.Combine(Fixtures.Scratch, $"downloads-merge-{Guid.NewGuid():N}"));
        using var downloads = new Downloads(store,
            (id, _) => Task.FromResult(Stream(id)), _ => Task.CompletedTask, new RangedServer());
        var first = Song("song0000014");
        var second = Song("song0000015");
        var group = new DownloadGroup("playlist:test", DownloadGroupKind.Playlist, "A Playlist", "Maker",
            null, [first, second], DateTimeOffset.UtcNow);

        downloads.Download([first, second], group);
        await WaitAsync(() => downloads.StateOf([first, second]).Phase == Downloads.Phase.Downloaded);
        downloads.Remove([first]);

        downloads.Download([second, first], group with { Songs = [second, first] });
        await WaitAsync(() => downloads.StateOf(first).Phase == Downloads.Phase.Downloaded);

        var held = Assert.Single(downloads.Groups);
        Assert.Equal([second.Id, first.Id], held.Songs.Select(song => song.Id));
        Assert.Equal(Downloads.Phase.Downloaded, downloads.StateOf(held.Songs).Phase);
    }

    [Fact]
    public async Task AnAlreadyDownloadedCollectionCanBeRememberedLater()
    {
        var store = new AudioStore(Path.Combine(Fixtures.Scratch, $"downloads-remember-{Guid.NewGuid():N}"));
        using var downloads = new Downloads(store, (id, _) => Task.FromResult(Stream(id)), _ => Task.CompletedTask, new RangedServer());
        var song = Song("song0000016");

        downloads.Download([song]);
        await WaitAsync(() => downloads.StateOf(song).Phase == Downloads.Phase.Downloaded);
        Assert.Empty(downloads.Groups);

        downloads.Remember(new DownloadGroup("album:late", DownloadGroupKind.Album, "Late Album", "Artist",
            null, [song], DateTimeOffset.UtcNow));

        var held = Assert.Single(downloads.Groups);
        Assert.Equal("album:late", held.Id);
        Assert.Equal([song.Id], held.Songs.Select(s => s.Id));
        Assert.Equal(Downloads.Phase.Downloaded, downloads.StateOf(held.Songs).Phase);
    }

    [Fact]
    public async Task ASongDownloadedOnItsOwnHasNoCollectionCard()
    {
        var store = new AudioStore(Path.Combine(Fixtures.Scratch, $"downloads-loose-{Guid.NewGuid():N}"));
        using var downloads = new Downloads(store, (id, _) => Task.FromResult(Stream(id)), _ => Task.CompletedTask, new RangedServer());
        var song = Song("song0000013");

        downloads.Download([song]);
        await WaitAsync(() => downloads.StateOf(song).Phase == Downloads.Phase.Downloaded);

        Assert.Empty(downloads.Groups);
        Assert.Empty(downloads.GroupedSongIds);
    }

    private static async Task WaitAsync(Func<bool> done)
    {
        for (var i = 0; i < 250 && !done(); i++) await Task.Delay(20);
    }

    /// <summary>googlevideo, answering ranges of a file of <see cref="Length"/> bytes.</summary>
    private sealed class RangedServer : HttpMessageHandler
    {
        private int _requests;

        public int Requests => _requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Interlocked.Increment(ref _requests);
            var range = request.Headers.GetValues("Range").Single()["bytes=".Length..].Split('-');
            var from = long.Parse(range[0]);
            var to = Math.Min(long.Parse(range[1]), Length - 1);
            var body = new byte[to - from + 1];
            for (var i = 0; i < body.Length; i++) body[i] = (byte)((from + i) % 251);
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(body) };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, Length);
            return Task.FromResult(response);
        }
    }
}
