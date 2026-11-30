using Allegiance.Core.Transport;

namespace Allegiance.Server;

/// <summary>
/// P1116 (item 4b) — the seam that keeps <c>Microsoft.AspNetCore.*</c> out of the
/// server's boot path.
/// <para>
/// <see cref="WebSocketServerTransport"/> is the only type in this assembly that
/// uses ASP.NET (Kestrel + <c>WebApplication</c>), and
/// <c>Microsoft.AspNetCore.App</c> has no Android runtime. The shared Android head
/// links this assembly as a plain library for its types, so on the panel the
/// framework assemblies are simply absent: the JIT must never have to resolve a
/// type from them. A <c>new WebSocketServerTransport(...)</c> written inline in
/// <c>Server.BindHostAndTransport</c> — or a lambda inferring that type as
/// <c>ServerTransportMux.Add&lt;T&gt;</c>'s <c>T</c> — is resolved when that
/// method is compiled, even with the listener switched off.
/// </para>
/// <para>
/// Moving the construction into this factory (whose own signature only names
/// <see cref="IServerTransport"/>, <see cref="ITransportSite"/> and
/// <see cref="WebSocketConfig"/>) means the factory body — the only place that
/// touches the ASP.NET type — is compiled when it is CALLED, i.e. only when
/// <c>webSocket.enabled</c> is set. The TCP/loopback skirmish path never calls
/// it. Desktop and Docker server builds keep the identical listener: same class,
/// same settings, same limits.
/// </para>
/// </summary>
internal static class WebSocketTransportFactory
{
    internal static IServerTransport Create(ITransportSite site, WebSocketConfig settings,
        EgressAccounting? egress, ReliableTelemetry? reliable, ServerCounters? counters)
        => new WebSocketServerTransport(site, settings)
        {
            Egress = egress,
            Reliable = reliable,
            ServerCounters = counters,
        };
}
