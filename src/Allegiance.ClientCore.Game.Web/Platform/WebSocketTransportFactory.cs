using Allegiance.Core.Transport;

namespace Allegiance.Server;

/// <summary>A page cannot listen for connections.</summary>
internal static class WebSocketTransportFactory
{
    internal static IServerTransport Create(ITransportSite site, WebSocketConfig settings,
        EgressAccounting? egress, ReliableTelemetry? reliable, ServerCounters? counters)
        => throw new PlatformNotSupportedException("A page cannot listen for connections.");
}
