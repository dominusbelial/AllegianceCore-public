using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Allegiance.Update.Remodel;

/// <summary>
/// RP1 — where packs come from. The address is the client's own: the feed the player or the packager set for the updater
/// (<c>ALLEGIANCE_UPDATE_FEED</c>, <c>--update-feed</c>), else the project's release page. The updater can also learn a feed from a lobby
/// (<c>/api/update/info</c>); packs never do. HTTPS only. A request carries nothing but the file's address and, to go on with a
/// broken download, the byte to start from.
/// </summary>
public sealed class RemodelPackSource : IDisposable
{
    /// <summary>A release of its own, so that packs and game versions do not wait for each other.</summary>
    public const string Official = "https://github.com/dominusbelial/AllegianceCore-public/releases/download/remodel-packs/";
    /// <summary>Where GitHub sends the download of a release file.</summary>
    private static readonly string[] GitHubFiles = ["release-assets.githubusercontent.com", "objects.githubusercontent.com"];
    private const int MaxRedirects = 5;

    private readonly Uri _base;
    private readonly bool _allowLocalHttp;
    private readonly HttpClient _http;

    /// <param name="allowLocalHttp">Tests and proofs only: plain HTTP to this same machine.</param>
    internal RemodelPackSource(string address, bool allowLocalHttp, HttpMessageHandler? handler = null)
    {
        _allowLocalHttp = allowLocalHttp;
        if (!Uri.TryCreate(address.TrimEnd('/') + "/", UriKind.Absolute, out var uri) || !Secure(uri) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new RemodelPackException("The address for remodel packs must start with https://.");
        _base = uri;
        _http = new(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(15), AutomaticDecompression = DecompressionMethods.None,
        })
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    public RemodelPackSource(string address) : this(address, false) { }

    /// <summary>For <c>tools/rp1-remodel-pack-proof</c>: a server on this machine, never another one.</summary>
    public static RemodelPackSource ForLocalProof(string address) => new(address, true);

    /// <summary>The client's own release setting, else the project's page. A lobby's or a server's word is not asked for.</summary>
    public static string AddressFrom(string? ownFeed) => string.IsNullOrWhiteSpace(ownFeed) ? Official : ownFeed.Trim();

    private bool Secure(Uri uri) => uri.UserInfo.Length == 0
        && (uri.Scheme == Uri.UriSchemeHttps || _allowLocalHttp && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);

    /// <summary>The same host, or from GitHub to the hosts that hold its release files. Anything else is refused.</summary>
    internal bool MayFollow(Uri to) => Secure(to) && (to.Authority == _base.Authority || _base.Authority == "github.com" && GitHubFiles.Contains(to.Authority));

    /// <summary>Opens a file at the address from byte <paramref name="from"/>. The answer may still start at 0: see <see cref="StartOf"/>.</summary>
    internal async Task<HttpResponseMessage> OpenAsync(string name, long from, CancellationToken stop)
    {
        var uri = new Uri(_base, name);
        try
        {
            for (int i = 0; i <= MaxRedirects; i++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                if (from > 0) request.Headers.Range = new RangeHeaderValue(from, null);
                var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
                int status = (int)response.StatusCode;
                if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.PartialContent) return response;
                using (response)
                {
                    if (status is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
                    {
                        uri = new Uri(uri, location);
                        if (!MayFollow(uri)) throw new RemodelPackException("The download was sent to an address the game does not trust.");
                        continue;
                    }
                    // Nothing left from there on: the file is another one now. From the start, then; the checksum decides.
                    if (status is 416 && from > 0) { from = 0; continue; }
                    if (status is 404 or 410) throw new RemodelPackException("A file of the pack is missing on the server.", missing: true);
                    throw new RemodelPackException($"The server answered with error {status}.", retry: status is 403 or 408 or 429 or >= 500);
                }
            }
            throw new RemodelPackException("The server sends the download in circles.");
        }
        catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !stop.IsCancellationRequested)
        { throw new RemodelPackException("The server cannot be reached.", retry: true); }
    }

    /// <summary>The byte an answer starts with. A server that ignores ranges starts again at 0.</summary>
    internal static long StartOf(HttpResponseMessage response, long wanted, long size)
    {
        if (response.StatusCode != HttpStatusCode.PartialContent) return 0;
        var range = response.Content.Headers.ContentRange;
        if (range?.From != wanted || range.HasLength && range.Length != size) throw new RemodelPackException("The server sent another piece than asked for.", retry: true);
        return wanted;
    }

    /// <summary>A small file, whole.</summary>
    internal async Task<byte[]> ReadAsync(string name, long limit, CancellationToken stop)
    {
        using var slow = CancellationTokenSource.CreateLinkedTokenSource(stop);
        slow.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            using var response = await OpenAsync(name, 0, slow.Token).ConfigureAwait(false);
            using var body = await response.Content.ReadAsStreamAsync(slow.Token).ConfigureAwait(false);
            using var all = new MemoryStream();
            byte[] buffer = new byte[16 * 1024];
            for (int n; (n = await body.ReadAsync(buffer, slow.Token).ConfigureAwait(false)) > 0;)
            {
                if (all.Length + n > limit) throw new RemodelPackException("The pack's description is too large.");
                all.Write(buffer, 0, n);
            }
            return all.ToArray();
        }
        catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !stop.IsCancellationRequested)
        { throw new RemodelPackException("The server cannot be reached.", retry: true); }
    }

    public void Dispose() => _http.Dispose();
}
