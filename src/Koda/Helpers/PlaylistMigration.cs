using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Koda.Core;
using Koda.Services;

namespace Koda.Helpers;

/// <summary>Moves playlists made on this PC into a signed-in YouTube Music account. Local-only
/// playlists stay here; this is the bridge for the drafts made while signed out or offline.</summary>
public static class PlaylistMigration
{
    private static int _uploads;

    /// <summary>True while a move is in flight, so an account sync does not also open the offer.</summary>
    public static bool IsUploading => Volatile.Read(ref _uploads) > 0;

    /// <summary>The local playlists that were not deliberately kept here and are not already
    /// linked to an account copy.</summary>
    public static UserPlaylist[] Drafts() =>
        [.. App.Library.UserPlaylists.Where(p => p.RemoteId is null && !p.LocalOnly)];

    /// <summary>A record left between "the account copy exists" and "the local record is gone"
    /// by a crash. The account already has it, so only the local cleanup is left.</summary>
    public static void Cleanup()
    {
        foreach (var leftover in App.Library.UserPlaylists.Where(p => p.RemoteId is not null).ToArray())
        {
            App.Library.DeletePlaylist(leftover.Id);
        }
    }

    public static void KeepLocal(IReadOnlyList<UserPlaylist> drafts) =>
        App.Library.KeepPlaylistsLocal(drafts.Select(p => p.Id));

    /// <summary>Uploads the drafts in order. A same-named playlist the account owns receives the
    /// missing songs instead of a duplicate; anything else becomes a new account playlist. A
    /// failure leaves the draft here for the next try.</summary>
    public static async Task<UploadResult> UploadAsync(IReadOnlyList<UserPlaylist> drafts,
        CancellationToken cancellation = default, bool includeLocalOnly = false)
    {
        drafts = drafts
            .Where(p => p.RemoteId is null && (includeLocalOnly || !p.LocalOnly))
            .ToArray();
        if (drafts.Count == 0)
        {
            return new UploadResult(0, 0, 0);
        }

        if (!App.Account.IsSignedIn || App.Account.IsExpired)
        {
            return new UploadResult(0, 0, drafts.Count);
        }

        Interlocked.Increment(ref _uploads);
        try
        {
            // The account's list decides whether a same-named playlist can be merged. A sync
            // that just finished is current; this also covers turning sync on in Settings.
            try
            {
                if (!App.Account.IsSyncing)
                {
                    await App.Account.SyncAsync(force: true, cancellation: cancellation);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception error)
            {
                App.WriteError("Could not refresh YouTube Music before moving playlists", error);
            }

            var added = 0;
            var merged = 0;
            var failed = 0;

            foreach (var local in drafts)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    var owned = OwnedWithName(local.Name);
                    if (owned is not null)
                    {
                        var remoteSongs = await EngineHost.Music.PlaylistSongsAsync(
                            owned.Id, limit: 5000, cancellation: cancellation);
                        var known = remoteSongs.Select(song => song.Id).ToHashSet(StringComparer.Ordinal);
                        var missing = local.Songs.Where(song => !known.Contains(song.Id)).ToArray();
                        if (missing.Length > 0)
                        {
                            await App.Account.AddToPlaylistAsync(owned, missing, cancellation);
                        }

                        App.Library.MarkPlaylistUploaded(local.Id, owned.Id);
                        App.Library.DeletePlaylist(local.Id);
                        merged++;
                    }
                    else
                    {
                        var created = await App.Account.CreatePlaylistAsync(
                            UniqueName(local.Name), local.Songs, cancellation);
                        App.Library.MarkPlaylistUploaded(local.Id, created.Id);
                        App.Library.DeletePlaylist(local.Id);
                        added++;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception error)
                {
                    App.WriteError($"Could not add playlist “{local.Name}” to YouTube Music", error);
                    failed++;
                }
            }

            return new UploadResult(added, merged, failed);
        }
        finally
        {
            Interlocked.Decrement(ref _uploads);
        }
    }

    /// <summary>The same move for one playlist chosen from its menu, even one the listener kept
    /// here earlier.</summary>
    public static Task<UploadResult> UploadAsync(UserPlaylist playlist, bool includeLocalOnly = true,
        CancellationToken cancellation = default) =>
        UploadAsync(new[] { playlist }, cancellation, includeLocalOnly);

    private static PlaylistSummary? OwnedWithName(string name) =>
        App.Library.Playlists.FirstOrDefault(playlist =>
            string.Equals(playlist.Title, name, StringComparison.CurrentCultureIgnoreCase)
            && PlaylistAccess.IsOwned(playlist, App.Account.Info?.Name));

    /// <summary>A name that will not collide with a playlist the account already has under a
    /// different owner. Owned same-named playlists are merged instead.</summary>
    private static string UniqueName(string name)
    {
        var used = App.Library.Playlists
            .Select(playlist => playlist.Title)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (!used.Contains(name))
        {
            return name;
        }

        var candidate = $"{name} (from this PC)";
        for (var number = 2; used.Contains(candidate); number++)
        {
            candidate = $"{name} (from this PC {number})";
        }

        return candidate;
    }

    public sealed record UploadResult(int Added, int Merged, int Failed)
    {
        public int Succeeded => Added + Merged;
    }
}
