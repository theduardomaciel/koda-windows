using System.Text.Json;
using System.Text.Json.Serialization;

namespace Koda.Core.Storage;

/// <summary>What a downloaded collection is: the album or playlist itself, not just its songs.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DownloadGroupKind>))]
public enum DownloadGroupKind
{
    Album,
    Playlist,
}

/// <summary>
/// An album or playlist downloaded whole, kept with its songs so the Downloads page and the
/// collection's own view open with no connection. The songs are stored in the group as well as
/// in the audio store: a removed song stays listed here as one to download again, and the
/// collection's title and cover never need a fetch.
/// </summary>
public sealed record DownloadGroup(
    string Id,
    DownloadGroupKind Kind,
    string Title,
    string? Subtitle,
    Artwork? Artwork,
    Song[] Songs,
    DateTimeOffset Added)
{
    /// <summary>"Album" or "Playlist", the word the collection is known by in lists.</summary>
    public string KindLabel => Kind == DownloadGroupKind.Album ? "Album" : "Playlist";

    /// <summary>What a screen reader says for a collection card.</summary>
    public override string ToString() => Subtitle is { Length: > 0 } subtitle
        ? $"{Title}, {subtitle}"
        : Title;
}
