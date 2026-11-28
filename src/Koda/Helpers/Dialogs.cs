using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Koda.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Koda.Helpers;

/// <summary>What the listener chose when playlists made on this PC can move to the account.</summary>
public enum PlaylistUploadChoice
{
    Upload,
    KeepLocal,
    Later,
    /// <summary>Another dialog was already open; nothing was asked.</summary>
    Unavailable,
}

/// <summary>
/// Koda's three questions, asked the Windows way: a ContentDialog over the window,
/// with the primary button as the one that does the thing. A name cannot be empty,
/// and a destructive action never sits under the Enter key.
/// </summary>
public static class Dialogs
{
    private static XamlRoot? Root => App.Shell?.Content?.XamlRoot;

    /// <summary>Asks for a playlist name and makes it. Signed in with library sync on, it is
    /// created on YouTube Music; if that fails it becomes a local draft for the next upload.
    /// Signed out, or with library sync off, it is a local draft too. The sidebar's New
    /// Playlist opens it, a song's Add to playlist adds the songs and stays where the listener is.</summary>
    public static async Task CreatePlaylistAsync(IReadOnlyList<Song> songs)
    {
        var signedIn = App.Account.IsSignedIn && !App.Account.IsExpired;
        var syncOff = !App.Settings.SyncsYouTubeLibrary;
        var canSync = signedIn && !syncOff;

        var note = songs.Count == 0
            ? "Add songs to it from any song's menu."
            : songs.Count == 1
                ? "The song is added to it."
                : $"The {songs.Count} songs are added to it.";
        if (canSync)
        {
            note += " It is created on YouTube Music and syncs to your other devices.";
        }
        else if (syncOff)
        {
            note += " Library sync is off, so it stays on this PC for now.";
        }
        else
        {
            note += " It stays on this PC and can move to YouTube Music when you sign in.";
        }

        var name = await AskAsync("New Playlist", "", "Create", "Name", note);
        if (name is null)
        {
            return;
        }

        if (canSync)
        {
            try
            {
                var created = await App.Account.CreatePlaylistAsync(name, songs);
                if (songs.Count == 0)
                {
                    App.Shell?.OpenPlaylist(created.Id);
                }
                else
                {
                    App.Shell?.Note($"Created “{name}” on YouTube Music.");
                }

                return;
            }
            catch (Exception error)
            {
                // Offline or refused for now: keep the work as a local draft so it can move
                // when the account is reachable again.
                App.WriteError($"Could not create “{name}” on YouTube Music", error);
            }
        }

        // A local playlist is a draft until the listener explicitly keeps it here through the
        // offer shown when they connect; making a playlist while sync is off is not a promise
        // to keep it out of YouTube Music forever.
        var playlist = App.Library.CreatePlaylist(name, songs);
        App.Shell?.Note(syncOff
            ? !signedIn
                ? $"Created “{playlist.Name}” on this PC. Sign in and turn on library sync to move it."
                : $"Created “{playlist.Name}” on this PC. Turn on library sync to move it."
            : signedIn
                ? $"Saved “{playlist.Name}” on this PC. It will move to YouTube Music when you're online."
                : $"Created “{playlist.Name}”. It will move to YouTube Music when you sign in.");
        if (songs.Count == 0)
        {
            App.Shell?.NavigateRoot(typeof(Pages.UserPlaylistPage), playlist.Id);
        }
    }

    /// <summary>Asks for a new name; true when it was saved.</summary>
    public static async Task<bool> RenamePlaylistAsync(UserPlaylist playlist)
    {
        var name = await AskAsync(
            "Rename Playlist",
            playlist.Name,
            "Save",
            "Name",
            "The songs stay in it.");
        if (name is null || name == playlist.Name)
        {
            return false;
        }

        App.Library.RenamePlaylist(playlist.Id, name);
        return true;
    }

    /// <summary>Asks for a new name and renames the playlist on YouTube Music; true when it was saved.</summary>
    public static async Task<bool> RenameAccountPlaylistAsync(PlaylistSummary playlist)
    {
        var name = await AskAsync("Rename Playlist", playlist.Title, "Save", "Name",
            "The playlist is renamed on YouTube Music.");
        if (name is null || name == playlist.Title)
        {
            return false;
        }

        try
        {
            await App.Account.RenamePlaylistAsync(playlist, name);
            App.Shell?.Note($"Renamed to “{name}”.");
            return true;
        }
        catch (Exception error)
        {
            App.Shell?.Note($"{Errors.Title(error)}. {Errors.Describe(error)}");
            return false;
        }
    }

    /// <summary>Confirms and deletes a playlist the account owns; true when YouTube took it.</summary>
    public static async Task<bool> DeleteAccountPlaylistAsync(PlaylistSummary playlist)
    {
        if (!await ConfirmAsync($"Delete “{playlist.Title}” from YouTube Music?",
                "The playlist is removed from your account. Its songs stay in your library.", "Delete Playlist"))
        {
            return false;
        }

        try
        {
            await App.Account.DeletePlaylistAsync(playlist);
            App.Shell?.Note($"Deleted “{playlist.Title}” from YouTube Music.");
            return true;
        }
        catch (Exception error)
        {
            App.Shell?.Note($"{Errors.Title(error)}. {Errors.Describe(error)}");
            return false;
        }
    }

    /// <summary>Asks for a name and makes a video playlist on this PC with the video in it.</summary>
    public static async Task<Koda.Core.Video.VideoPlaylist?> CreateVideoPlaylistAsync(Koda.Core.Video.Video video)
    {
        var name = await AskAsync("New Video Playlist", "", "Create", "Name", "The video is added to it.");
        if (name is null)
        {
            return null;
        }

        var playlist = App.Library.CreateVideoPlaylist(name, [video]);
        App.Shell?.Note($"Created “{playlist.Name}”.");
        return playlist;
    }

    /// <summary>Asks for a new name for a video playlist; true when it was saved.</summary>
    public static async Task<bool> RenameVideoPlaylistAsync(Koda.Core.Video.VideoPlaylist playlist)
    {
        var name = await AskAsync("Rename Playlist", playlist.Name, "Save", "Name", "The videos stay in it.");
        if (name is null || name == playlist.Name)
        {
            return false;
        }

        App.Library.RenameVideoPlaylist(playlist.Id, name);
        return true;
    }

    /// <summary>A destructive question with a way out; true only when the action was chosen.</summary>
    public static async Task<bool> ConfirmAsync(string title, string message, string action)
    {
        var dialog = Build(title, message, action, close: "Cancel");
        dialog.DefaultButton = ContentDialogButton.Close;
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    /// <summary>Offers to move playlists made on this PC into the account. Adding merges any
    /// same-named owned playlist; keeping them here remembers the choice per playlist.</summary>
    public static async Task<PlaylistUploadChoice> AskToUploadPlaylistsAsync(IReadOnlyList<UserPlaylist> drafts)
    {
        var caption = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
        var secondary = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];

        var listed = string.Join("\n", drafts.Take(5).Select(playlist => $"• {playlist.Name}"));
        if (drafts.Count > 5)
        {
            listed += $"\n• and {drafts.Count - 5} more";
        }

        var panel = new StackPanel { Spacing = 10, MinWidth = 340 };
        panel.Children.Add(new TextBlock
        {
            Text = drafts.Count == 1
                ? "One playlist made on this PC isn't on YouTube Music yet."
                : $"{drafts.Count} playlists made on this PC aren't on YouTube Music yet.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock
        {
            Text = listed,
            Style = caption,
            Foreground = secondary,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Adding them puts them in your YouTube Music library. A playlist with the same name that you own gets the missing songs instead of a duplicate.",
            Style = caption,
            Foreground = secondary,
            TextWrapping = TextWrapping.Wrap,
        });

        var dialog = Build("Playlists on this PC", panel, "Add to YouTube Music", close: "Not now");
        dialog.SecondaryButtonText = "Keep on This PC";
        if (dialog.XamlRoot is null)
        {
            return PlaylistUploadChoice.Unavailable;
        }

        ContentDialogResult result;
        try
        {
            result = await dialog.ShowAsync();
        }
        catch (Exception)
        {
            // Another dialog is up, or the window is not ready yet: leave the offer for later.
            return PlaylistUploadChoice.Unavailable;
        }

        return result switch
        {
            ContentDialogResult.Primary => PlaylistUploadChoice.Upload,
            ContentDialogResult.Secondary => PlaylistUploadChoice.KeepLocal,
            _ => PlaylistUploadChoice.Later,
        };
    }

    /// <summary>Asks for the lossless server's address and, if it signs requests, its secret.
    /// Null when the listener backed out; the address must be an http or https URL.</summary>
    public static async Task<(string Url, string Secret)?> AskLosslessServerAsync(string? url, string? secret)
    {
        var caption = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
        var urlBox = new TextBox
        {
            Header = "Server address",
            Text = url ?? "",
            PlaceholderText = "https://example.com/a/your-token/",
            InputScope = new Microsoft.UI.Xaml.Input.InputScope
            {
                Names = { new InputScopeName(InputScopeNameValue.Url) },
            },
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(urlBox, "Server address");
        var secretBox = new PasswordBox
        {
            Header = "Secret (optional)",
            Password = secret ?? "",
            PlaceholderText = "Only if your server signs requests",
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(secretBox, "Secret");
        var problem = new TextBlock
        {
            Text = "Enter the full address, starting with https://.",
            Style = caption,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap,
        };
        var panel = new StackPanel { Spacing = 12, MinWidth = 360 };
        panel.Children.Add(new TextBlock
        {
            Text = "Lossless downloads come from a server you run or have access to. Koda has none built in.",
            Style = caption,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(urlBox);
        panel.Children.Add(problem);
        panel.Children.Add(secretBox);

        var dialog = Build("Lossless Server", panel, "Save", close: "Cancel");
        dialog.Opened += (_, _) => urlBox.Focus(FocusState.Programmatic);
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (!LosslessServer.IsValidUrl(urlBox.Text))
            {
                args.Cancel = true;
                problem.Visibility = Visibility.Visible;
                urlBox.Focus(FocusState.Programmatic);
            }
        };

        if (await ShowAsync(dialog) != ContentDialogResult.Primary)
        {
            return null;
        }

        return (urlBox.Text.Trim(), secretBox.Password.Trim());
    }

    private static async Task<string?> AskAsync(string title, string initial, string action, string label, string note,
        FrameworkElement? extra = null)
    {
        var input = new TextBox
        {
            Header = label,
            Text = initial,
            PlaceholderText = "My playlist",
            SelectionStart = initial.Length,
            MaxLength = 120,
        };
        var problem = new TextBlock
        {
            Text = "Give the playlist a name.",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            Visibility = Visibility.Collapsed,
        };
        var panel = new StackPanel { Spacing = 8, MinWidth = 320 };
        panel.Children.Add(input);
        panel.Children.Add(problem);
        if (extra is not null)
        {
            panel.Children.Add(extra);
        }

        panel.Children.Add(new TextBlock
        {
            Text = note,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            TextWrapping = TextWrapping.Wrap,
        });

        var dialog = Build(title, panel, action, close: "Cancel");
        var submitted = false;
        dialog.Opened += (_, _) =>
        {
            input.Focus(FocusState.Programmatic);
            input.SelectAll();
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (input.Text.Trim().Length == 0)
            {
                args.Cancel = true;
                problem.Visibility = Visibility.Visible;
                input.Focus(FocusState.Programmatic);
            }
        };

        // Enter creates; the dialog's default button takes it from the single-line field.
        input.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter && input.Text.Trim().Length > 0)
            {
                submitted = true;
                dialog.Hide();
                args.Handled = true;
            }
        };

        var result = await ShowAsync(dialog);
        return result == ContentDialogResult.Primary || submitted ? input.Text.Trim() : null;
    }

    private static ContentDialog Build(string title, object content, string action, string close) => new()
    {
        XamlRoot = Root,
        Title = title,
        Content = content,
        PrimaryButtonText = action,
        CloseButtonText = close,
        DefaultButton = ContentDialogButton.Primary,
    };

    private static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        if (dialog.XamlRoot is null)
        {
            return ContentDialogResult.None;
        }

        try
        {
            return await dialog.ShowAsync();
        }
        catch (Exception)
        {
            // A dialog is already up (opened from a menu inside another question):
            // the second one steps aside rather than crashing the app.
            return ContentDialogResult.None;
        }
    }
}
