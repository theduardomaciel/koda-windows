using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Koda.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Koda.Helpers;

/// <summary>
/// Koda's three questions, asked the Windows way: a ContentDialog over the window,
/// with the primary button as the one that does the thing. A name cannot be empty,
/// and a destructive action never sits under the Enter key.
/// </summary>
public static class Dialogs
{
    private static XamlRoot? Root => App.Shell?.Content?.XamlRoot;

    /// <summary>Asks for a playlist name and makes it; signed in, it is a YouTube Music playlist
    /// unless the listener clears the box. The sidebar's New Playlist opens it, a song's Add to
    /// playlist adds the songs and stays where the listener is.</summary>
    public static async Task CreatePlaylistAsync(IReadOnlyList<Song> songs)
    {
        var canSync = App.Account.IsSignedIn && !App.Account.IsExpired && App.Settings.SyncsYouTubeLibrary;
        var sync = new CheckBox
        {
            Content = "Save to YouTube Music",
            IsChecked = canSync,
            Visibility = canSync ? Visibility.Visible : Visibility.Collapsed,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(sync, "Save to YouTube Music");

        var note = songs.Count == 0
            ? "Add songs to it from any song's menu."
            : songs.Count == 1
                ? "The song is added to it."
                : $"The {songs.Count} songs are added to it.";
        if (canSync)
        {
            note += " Checked, it appears in your YouTube Music library.";
        }

        var name = await AskAsync("New Playlist", "", "Create", "Name", note, canSync ? sync : null);
        if (name is null)
        {
            return;
        }

        if (canSync && sync.IsChecked == true)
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
            }
            catch (Exception error)
            {
                App.Shell?.Note($"{Errors.Title(error)}. {Errors.Describe(error)}");
            }

            return;
        }

        var playlist = App.Library.CreatePlaylist(name, songs);
        if (songs.Count == 0)
        {
            App.Shell?.NavigateRoot(typeof(Pages.UserPlaylistPage), playlist.Id);
        }
        else
        {
            App.Shell?.Note($"Created “{playlist.Name}”.");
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
