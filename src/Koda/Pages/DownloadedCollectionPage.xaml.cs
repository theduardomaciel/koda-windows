using System;
using System.Collections.Generic;
using System.Linq;
using Koda.Core;
using Koda.Core.Storage;
using Koda.Helpers;
using Koda.Playback;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Koda.Pages;

/// <summary>
/// A downloaded album or playlist as the PC holds it: its stored cover and name, how much of it
/// is here, and the songs themselves. Nothing on this page needs a connection; a partial
/// collection's Download button fetches what is missing when there is one.
/// </summary>
public sealed partial class DownloadedCollectionPage : Page
{
    private string _id = "";
    private Song[] _songs = [];

    public DownloadedCollectionPage()
    {
        InitializeComponent();
        SongMenu.Attach(Tracks, () => _songs);
        App.Downloads.Changed += OnDownloadsChanged;
        Unloaded += (_, _) => App.Downloads.Changed -= OnDownloadsChanged;
    }

    protected override void OnNavigatedTo(NavigationEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (args.Parameter is string id)
        {
            _id = id;
        }

        Render();
    }

    private void OnDownloadsChanged() => DispatcherQueue.TryEnqueue(Render);

    private void Render()
    {
        var group = App.Downloads.Group(_id);
        if (group is null)
        {
            // Its last song left: the card is gone, so this page has nowhere to return to.
            App.Shell?.NavigateRoot(typeof(SongsPage), "downloads", "downloads");
            return;
        }

        _songs = App.Downloads.SongsOf(group);
        HeroKind.Text = group.Kind == DownloadGroupKind.Album ? "Downloaded album" : "Downloaded playlist";
        HeroTitle.Text = group.Title;
        HeroSubtitle.Text = group.Subtitle ?? "";
        HeroSubtitle.Visibility = string.IsNullOrWhiteSpace(group.Subtitle) ? Visibility.Collapsed : Visibility.Visible;
        Art.SetSource(HeroArt, group.Artwork);

        var (downloaded, onTheWay) = App.Downloads.CountsOf(group.Songs);
        var parts = new List<string>
        {
            $"{downloaded} of {group.Songs.Length} downloaded",
        };
        if (_songs.Length > 0)
        {
            var bytes = App.Downloads.BytesOf(_songs);
            if (bytes > 0)
            {
                parts.Add(Format.Bytes(bytes));
            }
        }

        if (onTheWay > 0)
        {
            parts.Add(onTheWay == 1 ? "1 downloading" : $"{onTheWay} downloading");
        }

        HeroMeta.Text = string.Join(" · ", parts);

        DownloadButton.Title = group.Title;
        DownloadButton.GroupId = group.Id;
        DownloadButton.GroupKind = group.Kind;
        DownloadButton.GroupSubtitle = group.Subtitle;
        DownloadButton.GroupArtwork = group.Artwork;
        DownloadButton.Songs = group.Songs;

        // An album's songs share the cover in the header, so its table stays plain. A
        // playlist's songs come from different albums, so each row keeps its own cover.
        Tracks.ItemTemplate = (DataTemplate)Application.Current.Resources[
            group.Kind == DownloadGroupKind.Album ? "AlbumTrackRowTemplate" : "TrackRowTemplate"];

        var present = _songs.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var rows = group.Songs.Select((song, index) => (song, index))
            .Where(pair => present.Contains(pair.song.Id))
            .Select(pair => new TrackRow(pair.index + 1, pair.song))
            .ToArray();
        Tracks.ItemsSource = rows;
        Tracks.Visibility = rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var any = rows.Length > 0;
        PlayButton.Visibility = ShuffleButton.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        if (!any)
        {
            Empty.Show("Nothing here yet",
                "This collection's songs are still downloading. They'll appear as they arrive.",
                "\uE896");
        }
    }

    private void OnTrackClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TrackRow row)
        {
            _ = PlaybackService.Instance.PlayNowAsync(row.Song, _songs);
        }
    }

    private void OnPlayClick(object sender, RoutedEventArgs e)
    {
        if (_songs.Length > 0)
        {
            _ = PlaybackService.Instance.PlayNowAsync(_songs[0], _songs);
        }
    }

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = PlaybackService.Instance.ShuffleAsync(_songs);
}
