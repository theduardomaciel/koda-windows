namespace Koda.Core;

/// <summary>
/// What a saved playlist says about who can change it. The library summary carries its
/// owner in the strapline ("meninocoiso • 19 tracks"), which is enough to tell an owned
/// playlist from one the listener only saved. The server remains the final judge; this
/// keeps "Add to playlist" from offering playlists YouTube will refuse.
/// </summary>
public static class PlaylistAccess
{
    /// <summary>True when the summary's owner is the active account and the playlist can be edited.</summary>
    public static bool IsOwned(PlaylistSummary playlist, string? accountName) =>
        IsOwned(OwnerOf(playlist), accountName);

    /// <summary>True when <paramref name="owner"/> names the account and is not a generated list.</summary>
    public static bool IsOwned(string? owner, string? accountName)
    {
        if (string.IsNullOrWhiteSpace(owner)) return false;
        var name = owner.Trim();
        // YouTube makes these, not the listener; edits are refused.
        if (name.StartsWith("Made for ", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Equals("YouTube Music", StringComparison.OrdinalIgnoreCase)) return false;
        // The placeholder used when a playlist is made before the account menu has answered.
        if (name.Equals("You", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrWhiteSpace(accountName)) return false;
        return name.Equals(accountName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The name before the strapline's bullet, or null when the playlist has no strapline.</summary>
    public static string? OwnerOf(PlaylistSummary playlist)
    {
        var subtitle = playlist.Subtitle;
        if (string.IsNullOrWhiteSpace(subtitle)) return null;
        var bullet = subtitle.IndexOf('•');
        var owner = (bullet >= 0 ? subtitle[..bullet] : subtitle).Trim();
        return owner.Length == 0 ? null : owner;
    }

    /// <summary>The count after the strapline's bullet ("19 tracks"), when there is one.</summary>
    public static string? CountOf(PlaylistSummary playlist)
    {
        var subtitle = playlist.Subtitle;
        if (string.IsNullOrWhiteSpace(subtitle)) return null;
        var bullet = subtitle.IndexOf('•');
        if (bullet < 0) return null;
        var count = subtitle[(bullet + 1)..].Trim();
        return count.Length == 0 ? null : count;
    }
}
