using System.Net.Http;

namespace SteamToolkit.Services;

/// <summary>
/// Reachability checks for Steam's store and community web services, using a single
/// shared HttpClient and a short timeout so a network hiccup never hangs the UI.
/// </summary>
public sealed class SteamStatusService
{
    private static readonly HttpClient SharedClient = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public Task<bool> CheckStoreReachableAsync() => CheckReachableAsync("https://store.steampowered.com");

    public Task<bool> CheckCommunityReachableAsync() => CheckReachableAsync("https://steamcommunity.com");

    private static async Task<bool> CheckReachableAsync(string url)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            using var response = await SharedClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            return response.IsSuccessStatusCode || (int)response.StatusCode < 500;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (TaskCanceledException)
        {
            return false;
        }
    }
}
