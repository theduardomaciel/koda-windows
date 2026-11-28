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
    private DownloadGroup? _group;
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
        var group = _group = App.Downloads.Group(_id);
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

        var downloaded = group.Songs.Count(s => App.Downloads.StateOf(s).Phase == Downloads.Phase.Downloaded);
        var onTheWay = group.Songs.Count(s => App.Downloads.StateOf(s).Phase
            is Downloads.Phase.Waiting or Downloads.Phase.Downloading);
        var parts = new List<string>
        {
            $"{downloaded} of {Format.Songs(group.Songs.Length)} downloaded",
        };
        if (_songs.Length > 0)
        {
            parts.Add(Format.Bytes(App.Downloads.BytesOf(_songs)));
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

        var rows = group.Songs.Select((song, index) => (song, index))
            .Where(pair => App.Downloads.StateOf(pair.song).Phase != Downloads.Phase.None)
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
