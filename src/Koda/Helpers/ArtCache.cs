using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Koda.Core;

namespace Koda.Helpers;

/// <summary>
/// Covers kept on disk so a page opens with its art instead of an empty placeholder: one
/// canonical 512 px copy per image, shared by every size the app draws. The first sight of a
/// cover still comes down the network; every later one (and every one after a relaunch or
/// without a connection) comes from here.
///
/// The cache is bounded at about 200 MB / 800 covers, oldest first. Covers belonging to a
/// downloaded album or playlist are pinned: neither pruning nor Clear removes them.
/// </summary>
public static class ArtCache
{
    private const int Pixels = 512;
    private const long LimitBytes = 200_000_000;
    private const int LimitFiles = 800;
    private static readonly string[] Extensions = [".jpg", ".png", ".webp", ".gif"];
    private static readonly string Folder = Path.Combine(DataPaths.Root, "art");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly ConcurrentDictionary<string, string?> Known = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<Task<string?>>> Running = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, DateTimeOffset> Failed = new(StringComparer.Ordinal);
    private static readonly object UsageGate = new();
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);
    private static long _usageBytes;
    private static int _usageCount;
    private static bool _usageKnown;
    private static int _pruning;

    static ArtCache() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("Koda/1.0");

    /// <summary>A stable name for the image, independent of the size asked for.</summary>
    public static string KeyOf(Artwork artwork) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(artwork.Resized(Pixels).AbsoluteUri)));

    /// <summary>The local file for this image, when it has already been kept.</summary>
    public static Uri? Cached(Artwork artwork)
    {
        var key = KeyOf(artwork);
        if (!Known.TryGetValue(key, out var path) || (path is not null && !File.Exists(path)))
        {
            path = Find(key);
            Known[key] = path;
        }

        return path is null ? null : new Uri(path);
    }

    /// <summary>Fetch and keep an image when it is not here yet; null when it cannot be had.</summary>
    public static async Task<string?> RememberAsync(Artwork? artwork)
    {
        if (artwork is null)
        {
            return null;
        }

        if (artwork.Url.IsFile && File.Exists(artwork.Url.LocalPath))
        {
            return artwork.Url.LocalPath;
        }

        var key = KeyOf(artwork);
        if (Known.TryGetValue(key, out var known) && known is not null)
        {
            return known;
        }

        if (Failed.TryGetValue(key, out var failedAt) && DateTimeOffset.UtcNow - failedAt < RetryAfter)
        {
            return null;
        }

        var lazy = Running.GetOrAdd(key, _ => new Lazy<Task<string?>>(() => DownloadAsync(key, artwork)));
        try
        {
            return await lazy.Value.ConfigureAwait(false);
        }
        finally
        {
            if (Running.TryGetValue(key, out var current) && ReferenceEquals(current, lazy))
            {
                Running.TryRemove(key, out _);
            }
        }
    }

    /// <summary>Keep the covers of downloaded albums and playlists here even if their cards have
    /// not been drawn yet, so Clear never leaves a download without art.</summary>
    public static async Task RememberDownloadsAsync()
    {
        foreach (var artwork in App.Downloads.Groups.Select(group => group.Artwork).OfType<Artwork>())
        {
            await RememberAsync(artwork).ConfigureAwait(false);
        }
    }

    /// <summary>How much the cover cache takes, for Settings.</summary>
    public static (long Bytes, int Count) Usage()
    {
        lock (UsageGate)
        {
            if (_usageKnown)
            {
                return (_usageBytes, _usageCount);
            }
        }

        var (bytes, count) = Scan();
        lock (UsageGate)
        {
            _usageBytes = bytes;
            _usageCount = count;
            _usageKnown = true;
        }

        return (bytes, count);
    }

    private static (long Bytes, int Count) Scan()
    {
        try
        {
            if (!Directory.Exists(Folder))
            {
                return (0, 0);
            }

            var files = new DirectoryInfo(Folder).GetFiles();
            return (files.Sum(file => file.Length), files.Length);
        }
        catch (Exception)
        {
            return (0, 0);
        }
    }

    private static void InvalidateUsage()
    {
        lock (UsageGate)
        {
            _usageKnown = false;
        }
    }

    /// <summary>Empty the cache. Covers used by downloaded collections stay unless
    /// <paramref name="keepDownloads"/> is false.</summary>
    public static void Clear(bool keepDownloads = true)
    {
        HashSet<string> pinned = keepDownloads ? PinnedKeys() : [];
        try
        {
            if (!Directory.Exists(Folder))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(Folder))
            {
                var key = Path.GetFileNameWithoutExtension(file);
                if (pinned.Contains(key))
                {
                    continue;
                }

                try
                {
                    File.Delete(file);
                    Known.TryRemove(key, out _);
                    Failed.TryRemove(key, out _);
                }
                catch (Exception)
                {
                    // A cover left behind is a few kilobytes; the next Clear can take it.
                }
            }
        }
        catch (Exception)
        {
            // The cache is an improvement, never a requirement.
        }

        Failed.Clear();
        InvalidateUsage();
    }

    private static string? Find(string key)
    {
        try
        {
            if (!Directory.Exists(Folder))
            {
                return null;
            }

            foreach (var extension in Extensions)
            {
                var path = Path.Combine(Folder, key + extension);
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }
        catch (Exception)
        {
            // Treat an unreadable cache as empty.
        }

        return null;
    }

    private static async Task<string?> DownloadAsync(string key, Artwork artwork)
    {
        try
        {
            using var response = await Http.GetAsync(artwork.Resized(Pixels)).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is not null && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                return null;
            }

            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, key + ExtensionOf(bytes, mediaType));
            var temp = $"{path}.{Environment.ProcessId}.tmp";
            await File.WriteAllBytesAsync(temp, bytes).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
            Known[key] = path;
            Failed.TryRemove(key, out _);
            InvalidateUsage();
            Prune();
            return path;
        }
        catch (Exception)
        {
            // A broken or expired URL still gets whatever was kept before.
            Failed[key] = DateTimeOffset.UtcNow;
            var found = Find(key);
            Known[key] = found;
            return found;
        }
    }

    private static string ExtensionOf(byte[] bytes, string? mediaType)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8)
        {
            return ".jpg";
        }

        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return ".png";
        }

        if (bytes.Length >= 12 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I'
            && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
            && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
        {
            return ".webp";
        }

        if (bytes.Length >= 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F')
        {
            return ".gif";
        }

        return mediaType switch
        {
            "image/png" => ".png",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            _ => ".jpg",
        };
    }

    /// <summary>Bring the folder back under its limits in the background, leaving pinned covers.</summary>
    private static void Prune()
    {
        if (Interlocked.Exchange(ref _pruning, 1) == 1)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                PruneCore();
            }
            catch (Exception)
            {
                // The limits are a courtesy; a full cache does not break playback.
            }
            finally
            {
                Interlocked.Exchange(ref _pruning, 0);
            }
        });
    }

    private static void PruneCore()
    {
        if (!Directory.Exists(Folder))
        {
            return;
        }

        var pinned = PinnedKeys();
        var files = new DirectoryInfo(Folder).GetFiles().OrderBy(file => file.LastWriteTimeUtc).ToArray();
        var total = files.Sum(file => file.Length);
        var count = files.Length;
        var removed = false;
        foreach (var file in files)
        {
            if (total <= LimitBytes && count <= LimitFiles)
            {
                break;
            }

            var key = Path.GetFileNameWithoutExtension(file.Name);
            if (pinned.Contains(key))
            {
                continue;
            }

            try
            {
                total -= file.Length;
                count--;
                file.Delete();
                Known.TryRemove(key, out _);
                removed = true;
            }
            catch (Exception)
            {
                // In use right now: a later prune will take it.
            }
        }

        if (removed) InvalidateUsage();
    }

    /// <summary>The cache names of covers a downloaded album or playlist needs offline.</summary>
    private static HashSet<string> PinnedKeys()
    {
        try
        {
            return [.. App.Downloads.Groups.Select(group => group.Artwork).OfType<Artwork>().Select(KeyOf)];
        }
        catch (Exception)
        {
            return [];
        }
    }
}
