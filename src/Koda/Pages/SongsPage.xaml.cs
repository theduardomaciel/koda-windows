using System;
using System.Collections.Generic;
using System.Linq;
using Koda.Core;
using Koda.Core.Storage;
using Koda.Helpers;
using Koda.Playback;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.UI;

namespace Koda.Pages;

/// <summary>
/// A collection of songs from the library: Songs, Liked Songs, Downloads or Ready Offline.
/// Downloads shows the albums and playlists it holds above the songs that stand alone; the
/// rest have one cover, the count and listening time, Play and Shuffle, a sort for the library
/// views, and the songs themselves as dense rows.
/// </summary>
public sealed partial class SongsPage : Page
{
    private string _source = "liked";
    private Song[] _songs = [];
    private Song[] _playSongs = [];
    private string _downloadCards = "";

    public SongsPage()
    {
        InitializeComponent();
        SongMenu.Attach(Songs, () => _songs);
        DownloadCollections.ContextRequested += OnCollectionContextRequested;
        App.Library.Changed += OnLibraryChanged;
        App.AudioStore.Changed += OnLibraryChanged;
        App.Downloads.Changed += OnDownloadsChanged;
        App.Account.Changed += OnAccountChanged;
        Unloaded += (_, _) =>
        {
            App.Library.Changed -= OnLibraryChanged;
            App.AudioStore.Changed -= OnLibraryChanged;
            App.Downloads.Changed -= OnDownloadsChanged;
            App.Account.Changed -= OnAccountChanged;
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (args.Parameter is string source)
        {
            _source = source;
        }

        if (_source == "mix")
        {
            _songs = App.MixSongs;
        }

        HeroTitle.Text = _source switch
        {
            "songs" => "Songs",
            "downloads" => "Downloads",
            "offline" => "Ready Offline",
            "mix" => "Your Mix",
            _ => "Liked Songs",
        };
        var (glyph, tint) = _source switch
        {
            "songs" => ("\uE8D6", Color.FromArgb(255, 38, 148, 160)),
            "downloads" => ("\uE896", Color.FromArgb(255, 43, 124, 211)),
            "offline" => ("\uE709", Color.FromArgb(255, 31, 146, 84)),
            // A generated mix, not the listener's likes: its own equalizer mark, in the violet
            // of the mix card on Home, rather than the Liked Songs heart.
            "mix" => ("\uE9E9", Color.FromArgb(255, 90, 79, 207)),
            _ => ("\uEB52", Color.FromArgb(255, 227, 76, 122)),
        };
        HeroGlyph.Glyph = glyph;
        HeroCover.Background = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = tint, Offset = 0 },
                new GradientStop { Color = Color.FromArgb(255, (byte)(tint.R * 0.68), (byte)(tint.G * 0.68), (byte)(tint.B * 0.68)), Offset = 1 },
            },
        };

        Render();
    }

    private void OnLibraryChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        // A play moves Recent and the stats, but the library's songs are the same. Keep a
        // large list still while something is playing instead of rebuilding it under the pointer.
        if (_source == "songs" && SameSongSet(SourceSongs()))
        {
            return;
        }

        Render();
    });

    private void OnAccountChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_source == "songs" && !SameSongSet(SourceSongs()))
        {
            Render();
        }
    });

    /// <summary>A download moved on. Progress rewrites the line under the title and the
    /// collection cards; the song list is built again only when its own songs changed, so it
    /// does not flicker while songs come in.</summary>
    private void OnDownloadsChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_source is not ("downloads" or "songs"))
        {
            return;
        }

        RefreshDownloadCards();
        var songs = SourceSongs();
        var play = _source == "downloads" ? DownloadSongs() : songs;
        if (songs.Select(s => s.Id).SequenceEqual(_songs.Select(s => s.Id))
            && play.Select(s => s.Id).SequenceEqual(_playSongs.Select(s => s.Id)))
        {
            if (_source == "downloads")
            {
                HeroDetail.Text = DownloadsDetail();
            }

            return;
        }

        Render();
    });

    /// <summary>Whether the list holds the same songs, whatever order the current sort put them in.</summary>
    private bool SameSongSet(Song[] songs) =>
        songs.Length == _songs.Length
        && songs.Select(s => s.Id).ToHashSet(StringComparer.Ordinal).SetEquals(_songs.Select(s => s.Id));

    /// <summary>The count and time, the space taken, the albums and playlists held, and how
    /// many songs are still on their way.</summary>
    private string DownloadsDetail()
    {
        var all = App.Downloads.Songs;
        if (all.Length == 0)
        {
            return "";
        }

        var coming = all.Count(s => App.Downloads.StateOf(s).Phase
            is Downloads.Phase.Waiting or Downloads.Phase.Downloading);
        var groups = App.Downloads.Groups;
        var parts = new List<string> { Format.SongList(all), Format.Bytes(App.Downloads.Bytes) };
        if (groups.Length > 0)
        {
            parts.Add(CollectionLine(groups));
        }

        if (coming > 0)
        {
            parts.Add(coming == 1 ? "1 downloading" : $"{coming} downloading");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>"2 albums and 1 playlist", the way the hero counts the collections.</summary>
    private static string CollectionLine(DownloadGroup[] groups)
    {
        var albums = groups.Count(g => g.Kind == DownloadGroupKind.Album);
        var playlists = groups.Length - albums;
        var parts = new List<string>();
        if (albums > 0) parts.Add(albums == 1 ? "1 album" : $"{albums} albums");
        if (playlists > 0) parts.Add(playlists == 1 ? "1 playlist" : $"{playlists} playlists");
        return string.Join(" and ", parts);
    }

    /// <summary>The songs the current source shows, before anything else touches them. On
    /// Downloads that is the songs standing alone: collection songs live on their own card.</summary>
    private Song[] SourceSongs() => _source switch
    {
        "songs" => LibrarySongs(),
        "downloads" => StandaloneDownloads(),
        "offline" => App.AudioStore.CompleteSongs,
        "mix" => App.MixSongs,
        _ => SortedLiked(),
    };

    /// <summary>Every download, loose or in a collection: what Play and Shuffle act on.</summary>
    private Song[] DownloadSongs() => App.Downloads.Songs;

    /// <summary>Downloads that do not belong to a downloaded album or playlist.</summary>
    private Song[] StandaloneDownloads()
    {
        var grouped = App.Downloads.GroupedSongIds;
        return [.. App.Downloads.Songs.Where(song => !grouped.Contains(song.Id))];
    }

    // MARK: download collections

    /// <summary>The shelf of downloaded albums and playlists. Rebuilt only when what the cards
    /// say changes, so progress arriving a chunk at a time does not reset the row.</summary>
    private void RefreshDownloadCards()
    {
        if (_source != "downloads")
        {
            DownloadsHeader.Visibility = Visibility.Collapsed;
            return;
        }

        var cards = App.Downloads.Groups.Select(DownloadCard).ToArray();
        var signature = string.Join("|", cards.Select(c =>
            $"{c.Group.Id}:{c.Status}:{(int)Math.Round(c.Progress * 100)}"));
        if (signature != _downloadCards)
        {
            _downloadCards = signature;
            DownloadCollections.ItemsSource = cards;
        }

        DownloadsHeader.Visibility = cards.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SongsHeading.Visibility = cards.Length > 0 && _songs.Length > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private static DownloadCardItem DownloadCard(DownloadGroup group)
    {
        var total = group.Songs.Length;
        var downloaded = group.Songs.Count(s => App.Downloads.StateOf(s).Phase == Downloads.Phase.Downloaded);
        var onTheWay = group.Songs.Count(s => App.Downloads.StateOf(s).Phase
            is Downloads.Phase.Waiting or Downloads.Phase.Downloading);
        var state = App.Downloads.StateOf(group.Songs);
        var complete = total > 0 && downloaded == total;
        var progress = complete ? 1
            : state.Phase == Downloads.Phase.Downloading ? state.Progress
            : total == 0 ? 0
            : (double)downloaded / total;
        var status = complete
            ? "Downloaded"
            : onTheWay > 0 ? $"Downloading {Math.Round(progress * 100):0}%"
            : $"{downloaded} of {total} downloaded";
        var subtitle = string.IsNullOrWhiteSpace(group.Subtitle)
            ? group.KindLabel
            : $"{group.KindLabel} · {group.Subtitle}";
        return new DownloadCardItem(group, group.Title, subtitle, status, group.Artwork,
            complete, !complete, progress);
    }

    private void OnCollectionClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DownloadCardItem card)
        {
            Navigator.Go(typeof(DownloadedCollectionPage), card.Group.Id);
        }
    }

    /// <summary>The card's own menu: open its view, fetch what is missing, or let the whole
    /// download go. A partial collection has no other single place to remove it from.</summary>
    private void OnCollectionContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (args.OriginalSource is not FrameworkElement { DataContext: DownloadCardItem card })
        {
            return;
        }

        var menu = new MenuFlyout();
        menu.Items.Add(SongMenu.Item("Open", "\uE8E5",
            () => Navigator.Go(typeof(DownloadedCollectionPage), card.Group.Id)));
        if (!card.IsComplete)
        {
            menu.Items.Add(SongMenu.Item("Download the rest", "\uE896", async () =>
            {
                if (!await DownloadSpace.ConfirmAsync($"“{card.Group.Title}”"))
                {
                    return;
                }

                App.Downloads.Download(card.Group.Songs, card.Group);
            }));
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(SongMenu.Item("Remove download", "\uE74D", async () =>
        {
            if (await Dialogs.ConfirmAsync($"Remove the download of “{card.Group.Title}”?",
                    "It'll play from YouTube again, which needs a connection.", "Remove Download"))
            {
                App.Downloads.Remove(card.Group.Songs);
            }
        }));

        if (args.TryGetPosition(DownloadCollections, out var position))
        {
            menu.ShowAt(DownloadCollections, position);
        }
        else
        {
            menu.ShowAt(DownloadCollections);
        }

        args.Handled = true;
    }

    /// <summary>Everything saved to this library: the account's Library → Songs, likes,
    /// playlist songs and downloads, one row per song. A song only ever played is not here.</summary>
    private static Song[] LibrarySongs()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var songs = new List<Song>();

        void Add(IEnumerable<Song> source)
        {
            foreach (var song in source)
            {
                if (seen.Add(song.Id))
                {
                    songs.Add(song);
                }
            }
        }

        Add(App.Library.AccountSongs);
        Add(App.Library.Liked);
        foreach (var playlist in App.Library.UserPlaylists)
        {
            Add(playlist.Songs);
        }
        Add(App.Downloads.Songs);

        // The account returns Library → Songs newest-saved first, which is YouTube Music's
        // "Saved recently"; every local-only song follows it in the order it was added here.
        return Sorted(songs);
    }

    private void Render()
    {
        _songs = SourceSongs();
        _playSongs = _source == "downloads" ? DownloadSongs() : _songs;

        Songs.ItemsSource = _songs;
        HeroDetail.Text = _source == "downloads" ? DownloadsDetail() : _songs.Length == 0 ? "" : Format.SongList(_songs);
        RefreshDownloadCards();

        var any = _source == "downloads" ? _playSongs.Length > 0 : _songs.Length > 0;
        PlayButton.Visibility = ShuffleButton.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = any && _source == "downloads" ? Visibility.Visible : Visibility.Collapsed;
        ClearLabel.Text = "Remove all";
        ToolTipService.SetToolTip(ClearButton, "Remove every download");

        var sortable = (_source is "liked" or "songs") && _songs.Length > 1;
        SortButton.Visibility = sortable ? Visibility.Visible : Visibility.Collapsed;
        if (sortable)
        {
            SortButton.Content = SortTitle(App.Settings.SongSort);
            var menu = new MenuFlyout();
            foreach (var sort in Enum.GetValues<SongSort>())
            {
                var item = new RadioMenuFlyoutItem
                {
                    Text = SortTitle(sort),
                    GroupName = "SongSort",
                    IsChecked = App.Settings.SongSort == sort,
                };
                item.Click += (_, _) =>
                {
                    App.Settings.Update(s => s.SongSort = sort);
                    Render();
                };
                menu.Items.Add(item);
            }

            SortButton.Flyout = menu;
        }

        if (any)
        {
            Songs.Visibility = Visibility.Visible;
            Empty.Visibility = Visibility.Collapsed;
            return;
        }

        Songs.Visibility = Visibility.Collapsed;
        var (title, message, glyph) = _source switch
        {
            "songs" => ("No songs yet",
                "Songs in your YouTube Music library, and songs you like, download or add to a playlist, appear here.", "\uE8D6"),
            "downloads" => ("No downloads yet", "Right-click a song and choose Download, or use Download on an album or playlist. Downloads stay on this PC and play without a connection.", "\uE896"),
            "offline" => ("Nothing ready offline",
                "Songs you download, and songs you play all the way through, are kept on this PC and play without a connection.", "\uE709"),
            "mix" => ("Nothing in your mix yet",
                "Play a few songs and Koda will build a mix from what you listen to.", "\uE9E9"),
            _ => ("No liked songs yet", "Songs you like appear here. Right-click any song, or use the heart in the player bar.", "\uEB52"),
        };
        Empty.Show(title, message, glyph);
    }

    private Song[] SortedLiked() => Sorted(App.Library.Liked);

    private static Song[] Sorted(IEnumerable<Song> songs)
    {
        var list = songs as Song[] ?? [.. songs];
        return App.Settings.SongSort switch
        {
            SongSort.Title => [.. list.OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase)],
            SongSort.TitleDescending => [.. list.OrderByDescending(s => s.Title, StringComparer.CurrentCultureIgnoreCase)],
            SongSort.Artist => [.. list.OrderBy(s => s.ArtistLine, StringComparer.CurrentCultureIgnoreCase)],
            // Most played first; OrderByDescending is stable, so ties keep their source order.
            SongSort.MostPlayed => [.. list.OrderByDescending(App.Library.PlaysOf)],
            _ => list,
        };
    }

    private string SortTitle(SongSort sort) => _source == "songs"
        ? sort switch
        {
            SongSort.Recent => "Saved recently",
            SongSort.Title => "From A-Z",
            SongSort.TitleDescending => "From Z-A",
            SongSort.Artist => "Artist",
            _ => "Most played",
        }
        : sort switch
        {
            SongSort.Recent => "Recent",
            SongSort.Title => "Title",
            SongSort.TitleDescending => "Title Z-A",
            SongSort.Artist => "Artist",
            _ => "Most played",
        };

    private void OnSongClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Song song)
        {
            _ = PlaybackService.Instance.PlayNowAsync(song, _songs);
        }
    }

    private void OnPlayClick(object sender, RoutedEventArgs e)
    {
        if (_playSongs.Length > 0)
        {
            _ = PlaybackService.Instance.PlayNowAsync(_playSongs[0], _playSongs);
        }
    }

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = PlaybackService.Instance.ShuffleAsync(_playSongs);

    private async void OnClearClick(object sender, RoutedEventArgs e)
    {
        if (_source != "downloads")
        {
            return;
        }

        if (await Dialogs.ConfirmAsync("Remove all downloads?",
                "They'll play from YouTube again, which needs a connection.", "Remove All"))
        {
            App.Downloads.RemoveAll();
        }
    }
}
