using System.Net;
using System.Net.Http;
using SteamToolkit.Shared.Diagnostics;

namespace SteamToolkit.Steam;

public sealed record ServiceReachability(string Name, bool IsOnline, string Detail);

/// <summary>
/// Checks that Steam's public endpoints answer.
/// <para>
/// V1 treated <em>any</em> status below 500 as "online", so a captive-portal login page or a
/// corporate 403 block both reported Steam as up. Only a genuine success or redirect counts
/// here, and the result is described honestly as reachability rather than as Steam's own
/// service health.
/// </para>
/// </summary>
public sealed class SteamServerStatusService : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(6);

    private readonly HttpClient _client;
    private bool _disposed;

    public SteamServerStatusService()
    {
        _client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = Timeout
        };

        // Some edges reject requests without a user agent outright.
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("CarsSteamToolkit/2.0");
    }

    public Task<ServiceReachability> CheckStoreAsync(CancellationToken cancellationToken = default) =>
        CheckAsync("Steam Store", "https://store.steampowered.com/", cancellationToken);

    public Task<ServiceReachability> CheckCommunityAsync(CancellationToken cancellationToken = default) =>
        CheckAsync("Steam Community", "https://steamcommunity.com/", cancellationToken);

    public async Task<IReadOnlyList<ServiceReachability>> CheckAllAsync(CancellationToken cancellationToken = default)
    {
        var store = CheckStoreAsync(cancellationToken);
        var community = CheckCommunityAsync(cancellationToken);

        await Task.WhenAll(store, community).ConfigureAwait(false);
        return [await store.ConfigureAwait(false), await community.ConfigureAwait(false)];
    }

    private async Task<ServiceReachability> CheckAsync(string name, string url, CancellationToken cancellationToken)
    {
        if (_disposed) return new ServiceReachability(name, false, "Status checking has been shut down.");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            var code = (int)response.StatusCode;

            // 2xx and 3xx mean Steam answered. Anything else - including the 403s and 511s a
            // captive portal returns - is not evidence that Steam is reachable.
            if (code is >= 200 and < 400)
            {
                return new ServiceReachability(name, true, $"Reachable ({code}).");
            }

            return new ServiceReachability(name, false,
                response.StatusCode == HttpStatusCode.NetworkAuthenticationRequired
                    ? "A network sign-in page is intercepting the connection."
                    : $"Unexpected response ({code} {response.ReasonPhrase}).");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ServiceReachability(name, false, "Check cancelled.");
        }
        catch (OperationCanceledException)
        {
            return new ServiceReachability(name, false, $"No response within {Timeout.TotalSeconds:F0} seconds.");
        }
        catch (HttpRequestException ex)
        {
            return new ServiceReachability(name, false, $"Not reachable: {ex.Message}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or UriFormatException)
        {
            return new ServiceReachability(name, false, $"Could not check: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _client.Dispose();
    }
}
