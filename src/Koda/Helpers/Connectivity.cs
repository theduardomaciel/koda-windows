using System;
using Windows.Networking.Connectivity;

namespace Koda.Helpers;

/// <summary>
/// Whether this PC has a way to the internet, as Windows reports it. The shell follows this
/// rather than a failed request: Ready Offline is a place only while there is nowhere else to
/// play from.
/// </summary>
public static class Connectivity
{
    private static bool _watching;

    /// <summary>The connection came or went; raised on a background thread.</summary>
    public static event Action? Changed;

    /// <summary>True only with a profile that says the internet itself is reachable. A captive
    /// portal or a local network alone is not enough to play from YouTube.</summary>
    public static bool IsOnline
    {
        get
        {
            try
            {
                var profile = NetworkInformation.GetInternetConnectionProfile();
                return profile is not null
                    && profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
            }
            catch (Exception)
            {
                // Failing to read the connection is not proof that one exists.
                return false;
            }
        }
    }

    /// <summary>Listen for the connection coming and going; the first caller owns the
    /// subscription for the app's life.</summary>
    public static void Watch()
    {
        if (_watching)
        {
            return;
        }

        _watching = true;
        try
        {
            NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
        }
        catch (Exception)
        {
            // Without the event the shell keeps the state it started with.
        }
    }

    private static void OnNetworkStatusChanged(object sender) => Changed?.Invoke();
}
