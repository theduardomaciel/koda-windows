using System.Text.Json;
using Koda.Core;
using Koda.Core.Parsing;

namespace Koda.Core.Tests;

public class PlaylistTests
{
    [Fact]
    public void PlaylistPageReadsHeaderShelfAndContinuation()
    {
        var page = Pages.Playlist(Fixtures.Load("playlist.json"), "PLfCLUMeAUh5c");

        Assert.NotNull(page);
        Assert.Equal("Chill EDM Hits", page!.Playlist.Title);
        Assert.Null(page.Author); // the signed-out playlist carries no strapline
        Assert.Equal("144 songs • 6+ hours", page.DetailLine);
        Assert.Equal(100, page.Songs.Length); // the shelf's 101st entry is its continuation, not a track
        Assert.Equal("Faded", page.Songs[0].Title);
        Assert.Equal("60ItHLz5WEA", page.Songs[0].Id);
        Assert.NotNull(page.Continuation);
    }

    [Fact]
    public void ContinuationPageReadsAppendedItems()
    {
        var songs = Pages.PlaylistSongs(Fixtures.Load("playlist-continuation.json"));

        Assert.Equal(44, songs.Length);
        // No new token rides appended items; the shelf's own token already did its job.
        Assert.Null(Pages.PlaylistContinuation(Fixtures.Load("playlist-continuation.json")));
    }

    [Fact]
    public void EmptyRootParsesAsNoPage()
    {
        Assert.Null(Pages.Playlist(Json.Parse("{}"), "VLx"));
        Assert.Null(Pages.Album(Json.Parse("{}"), "MPREb_x"));
        Assert.Empty(Pages.PlaylistSongs(Json.Parse("{}")));
        Assert.Null(Pages.PlaylistContinuation(Json.Parse("{}")));
    }

    [Fact]
    public void APlaylistsStraplineNamesItsOwnerAndCount()
    {
        var playlist = new PlaylistSummary("PL1", "brasil.", "meninocoiso • 19 tracks", null);

        Assert.Equal("meninocoiso", PlaylistAccess.OwnerOf(playlist));
        Assert.Equal("19 tracks", PlaylistAccess.CountOf(playlist));
        Assert.True(PlaylistAccess.IsOwned(playlist, "meninocoiso"));
        Assert.True(PlaylistAccess.IsOwned(playlist, "MENINOCOISO"));
    }

    [Fact]
    public void SavedAndGeneratedPlaylistsAreNotEditable()
    {
        var saved = new PlaylistSummary("PL2", "crying and screaming", "Ayanamii • 23 tracks", null);
        var recap = new PlaylistSummary("PL3", "2025 Recap", "Made for meninocoiso • 100 songs", null);
        var mix = new PlaylistSummary("RD1", "Discover Mix", "YouTube Music", null);
        var bare = new PlaylistSummary("PL4", "Mine", null, null);

        Assert.False(PlaylistAccess.IsOwned(saved, "meninocoiso"));
        Assert.False(PlaylistAccess.IsOwned(recap, "meninocoiso"));
        Assert.False(PlaylistAccess.IsOwned(mix, "meninocoiso"));
        Assert.False(PlaylistAccess.IsOwned(bare, "meninocoiso"));
        Assert.False(PlaylistAccess.IsOwned(saved, null));
    }

    [Fact]
    public void APlaylistMadeBeforeTheAccountMenuAnsweredIsStillEditable()
    {
        var made = new PlaylistSummary("PL5", "New Playlist", "You • 0 tracks", null);

        Assert.True(PlaylistAccess.IsOwned(made, null));
        Assert.True(PlaylistAccess.IsOwned(made, "meninocoiso"));
    }

    [Fact]
    public void AnAccountPlaylistsSummaryUpdatesInPlaceAndLeavesAgain()
    {
        var library = new Library(null);
        var playlist = new PlaylistSummary("PL6", "One", "me • 1 track", null);

        library.UpsertPlaylist(playlist);
        library.UpsertPlaylist(playlist with { Title = "Renamed" });

        Assert.Equal("Renamed", Assert.Single(library.Playlists).Title);

        library.RemovePlaylist("PL6");

        Assert.Empty(library.Playlists);
    }

    [Fact]
    public void AFreshPlaylistCoverChangesOnlyTheCover()
    {
        var library = new Library(null);
        var stale = new Artwork(new Uri("https://i.ytimg.com/pl_c/PL6/studio_square_thumbnail.jpg?sqp=old"));
        var fresh = new Artwork(new Uri("https://yt3.googleusercontent.com/cover=s576"));
        library.UpsertPlaylist(new PlaylistSummary("PL6", "One", "me • 1 track", stale));

        library.RefreshPlaylistArtwork("PL6", fresh);

        var updated = Assert.Single(library.Playlists);
        Assert.Equal(fresh, updated.Artwork);
        Assert.Equal("One", updated.Title);
        Assert.Equal("me • 1 track", updated.Subtitle);

        // Neither an unknown playlist nor a page without art changes anything.
        library.RefreshPlaylistArtwork("PLmissing", fresh);
        library.RefreshPlaylistArtwork("PL6", null);
        Assert.Equal(fresh, Assert.Single(library.Playlists).Artwork);
    }

    [Fact]
    public void AnAccountSyncRefreshesAKnownCollectionsCover()
    {
        var library = new Library(null);
        var stale = new Artwork(new Uri("https://i.ytimg.com/pl_c/PL7/studio_square_thumbnail.jpg?sqp=old"));
        var fresh = new Artwork(new Uri("https://yt3.googleusercontent.com/cover=s576"));
        var playlist = new PlaylistSummary("PL7", "One", "me • 1 track", stale);
        var album = new AlbumSummary("MPRE1", "Album", "Artist", [], null, null, stale);
        var artist = new ArtistSummary("UC1", "Artist", null, stale);

        library.UpsertPlaylist(playlist);
        library.ToggleSave(album);
        library.ToggleSave(artist);

        library.MergeAccount([], [album with { Artwork = fresh }], [playlist with { Artwork = fresh }],
            [artist with { Artwork = fresh }]);

        Assert.Equal(fresh, Assert.Single(library.Playlists).Artwork);
        Assert.Equal(fresh, Assert.Single(library.Albums).Artwork);
        Assert.Equal(fresh, Assert.Single(library.Artists).Artwork);
        Assert.Equal("One", Assert.Single(library.Playlists).Title);
    }

    [Fact]
    public void APlaylistCanBeKeptHereOrLinkedToItsAccountCopy()
    {
        var library = new Library(null);
        var kept = library.CreatePlaylist("Kept", localOnly: true);
        var draft = library.CreatePlaylist("Draft");

        Assert.True(kept.LocalOnly);
        Assert.False(draft.LocalOnly);
        Assert.Null(draft.RemoteId);

        var modified = draft.Modified;
        library.KeepPlaylistsLocal(new[] { kept.Id });
        library.MarkPlaylistUploaded(draft.Id, "PLremote");

        Assert.True(library.UserPlaylist(kept.Id)!.LocalOnly);
        Assert.Equal("PLremote", library.UserPlaylist(draft.Id)!.RemoteId);
        // Bookkeeping does not count as an edit, so Recent order stays put.
        Assert.Equal(modified, library.UserPlaylist(draft.Id)!.Modified);
    }

    [Fact]
    public void ThePlaylistBookkeepingFieldsSurviveJson()
    {
        var playlist = new UserPlaylist(Guid.NewGuid(), "Mix", [], DateTimeOffset.Now, DateTimeOffset.Now)
        {
            LocalOnly = true,
            RemoteId = "PL1",
        };

        var back = JsonSerializer.Deserialize<UserPlaylist>(JsonSerializer.Serialize(playlist))!;

        Assert.True(back.LocalOnly);
        Assert.Equal("PL1", back.RemoteId);
    }
}
