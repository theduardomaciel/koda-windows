using System;
using System.IO;
using System.Threading.Tasks;
using Koda.Core;
using Koda.Core.Storage;

namespace Koda.Helpers;

/// <summary>
/// Keeps a download from filling the drive. Downloads are never evicted on their own, so the
/// listener is asked while there is still room to choose, and refused when there is not.
/// </summary>
public static class DownloadSpace
{
    /// <summary>Below this, a download asks first.</summary>
    private const long WarnBelow = 2_000_000_000;

    /// <summary>Below this, a download does not start at all.</summary>
    private const long RefuseBelow = 250_000_000;

    /// <summary>The drive that holds the audio store: its free room, its size and its name.</summary>
    public static (long Free, long Total, string Name)? Info()
    {
        try
        {
            var root = Path.GetPathRoot(App.AudioStore.StoreDirectory);
            if (string.IsNullOrEmpty(root))
            {
                return null;
            }

            var drive = new DriveInfo(root);
            return drive.IsReady
                ? (drive.AvailableFreeSpace, drive.TotalSize, drive.Name.TrimEnd(Path.DirectorySeparatorChar))
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The room left on the drive that holds the audio store, when it can be read.</summary>
    public static long? FreeBytes() => Info()?.Free;

    /// <summary>True when the download should go ahead. <paramref name="what"/> names it in the
    /// question, such as "“Espresso”" or "this album".</summary>
    public static async Task<bool> ConfirmAsync(string what)
    {
        if (FreeBytes() is not { } free)
        {
            return true;
        }

        if (free < RefuseBelow)
        {
            App.Shell?.Note($"Not enough space: only {Format.Bytes(free)} free on this PC.");
            return false;
        }

        if (free < WarnBelow)
        {
            return await Dialogs.ConfirmAsync($"Only {Format.Bytes(free)} free on this PC",
                $"Downloading {what} may fill the drive. Continue?", "Download");
        }

        return true;
    }
}
