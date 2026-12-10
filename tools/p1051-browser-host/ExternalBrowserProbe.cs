using System.Text.Json;
using RsClients;

// The external companion can require a real directory listing. It never
// manufactures a Rust listing, enrollment or browser identity response.
internal static class ExternalBrowserProbe
{
    internal static async Task<int> Run(string[] args)
    {
        if (args.Contains("--endpoint-help"))
        {
            Console.WriteLine(EndpointOptions.Help + " Browser companion: [--lobby-url URL] requires the real directory to list the endpoint. Chromium is a separate acceptance run.");
            return 0;
        }
        try
        {
            var options = EndpointOptions.Parse(args, "--lobby-url");
            if (EndpointOptions.Value(args, "--lobby-url") is { } text)
            {
                var lobby = new Uri(text, UriKind.Absolute);
                if (lobby.UserInfo.Length != 0 || lobby.Fragment.Length != 0 || lobby.Query.Length != 0
                    || !(lobby.Scheme == "https" || lobby.Scheme == "http" && lobby.IsLoopback))
                    throw new ArgumentException("--lobby-url requires HTTPS or loopback HTTP");
                using var http = new HttpClient { Timeout = options.Timeout };
                using var listing = JsonDocument.Parse(await http.GetStringAsync(new Uri(lobby.AbsoluteUri.TrimEnd('/') + "/api/servers")));
                bool found = listing.RootElement.EnumerateArray().Any(server =>
                    options.Endpoint.Scheme is "ws" or "wss"
                        ? server.TryGetProperty("webSocketUrl", out var route) && Uri.TryCreate(route.GetString(), UriKind.Absolute, out var uri) && uri == options.Endpoint
                        : server.TryGetProperty("address", out var address) && string.Equals(address.GetString(), options.Endpoint.Host, StringComparison.OrdinalIgnoreCase)
                            && server.TryGetProperty("port", out var port) && port.GetInt32() == options.Endpoint.Port);
                if (!found) throw new InvalidOperationException("The real lobby does not list the selected endpoint");
                Console.WriteLine("EXTERNAL_DIRECTORY_MATCH");
            }
            return await EndpointProbe.Run(args, "browser-host external transport companion", "--lobby-url");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("EXTERNAL_BROWSER_FAIL " + error.GetType().Name + ": " + error.Message);
            return 1;
        }
    }
}
