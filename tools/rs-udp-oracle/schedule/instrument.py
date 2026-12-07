#!/usr/bin/env python3
"""H29 production-copy oracle. Only external time, entropy and socket/drop taps.

All replacements fail closed. Scheduling/ACK/backoff/traversal decisions remain
in the source files compiled by this build, never an oracle reimplementation.
"""
from pathlib import Path
import sys
ROOT=Path(__file__).resolve().parents[3]
sys.path.insert(0,str(ROOT/'tools/rs-udp-oracle'))
from instrument import replace_once

def main():
    dest=Path(sys.argv[1]);dest.mkdir(parents=True,exist_ok=True)
    paths=list(sorted((ROOT/'src/Allegiance.Core/Transport').glob('UdpTransport*.cs')))
    paths += [ROOT/'src/Allegiance.Core/Transport'/name for name in ['StunBinding.cs','NatTraversalClient.cs','TransportFactory.cs']]
    for path in paths:
        text=path.read_text(encoding='utf-8-sig')
        for old,new in [('UdpTransport','ScheduleUdpTransport'),('UdpReceiveDelayWindow','ScheduleUdpReceiveDelayWindow'),('StunObservation','ScheduleStunObservation'),('IUdpReceiveDiagnostics','IScheduleUdpReceiveDiagnostics'),('DelayHistogram','ScheduleDelayHistogram'),('StunBinding','ScheduleStunBinding'),('NatTraversalClient','ScheduleNatTraversalClient'),('TransportFactory','ScheduleTransportFactory')]:text=text.replace(old,new)
        text=text.replace('Environment.TickCount64','Hooks.Now').replace('DateTimeOffset.UtcNow.ToUnixTimeSeconds()','Hooks.UnixSeconds').replace('DateTimeOffset.UtcNow','Hooks.UtcNow')
        text=text.replace('RandomNumberGenerator.GetBytes(32)','Hooks.Secret()').replace('RandomNumberGenerator.Fill(_hello.AsSpan(8, 16))','Hooks.Entropy(_hello.AsSpan(8, 16))')
        if path.name=='UdpTransport.cs':
            text=replace_once(text,'_worker.Start();','Hooks.StartWorker(ref _worker);')
            old='''int n = _socket!.SendTo(data, _socket.AddressFamily == AddressFamily.InterNetwork
                ? new IPEndPoint(endpoint.Address.MapToIPv4(), endpoint.Port) : endpoint);'''
            text=replace_once(text,old,'''int n = Hooks.Send is { } send ? send(data, endpoint) : _socket!.SendTo(data, _socket.AddressFamily == AddressFamily.InterNetwork
                ? new IPEndPoint(endpoint.Address.MapToIPv4(), endpoint.Port) : endpoint);''')
            text=replace_once(text,'if (!_peers.Remove(p.Id)) return;','if (!_peers.Remove(p.Id)) return;\n        Hooks.Drop?.Invoke(p.Id, reason);')
        if path.name=='UdpTransport.Scheduling.cs':
            text=replace_once(text,'_clientTimer!.Change(NextWait(Hooks.Now), Timeout.Infinite);','Hooks.Timer(NextWait(Hooks.Now));')
        if path.name=='UdpTransport.Traversal.cs':
            text=replace_once(text,'pending.Completion.Task.WaitAsync(TimeSpan.FromMilliseconds(500), cancellationToken)','Hooks.WaitBinding(pending.Completion.Task, 500, cancellationToken)')
            text=replace_once(text,'Task.Delay(100, cancellationToken)','Hooks.Delay(100, cancellationToken)')
            text=replace_once(text,'int sent = _socket.SendTo(packet, endpoint);','int sent = Hooks.Send is { } send ? send(packet, endpoint) : _socket.SendTo(packet, endpoint);')
        if path.name=='NatTraversalClient.cs':
            text=replace_once(text,'await transport.JoinAsync(endpoint.Address.ToString(), (ushort)endpoint.Port, playerName, ct).ConfigureAwait(false);','await Hooks.Join(transport, endpoint.Address.ToString(), (ushort)endpoint.Port, playerName, ct).ConfigureAwait(false);')
        if path.name=='StunBinding.cs':text=replace_once(text,'RandomNumberGenerator.Fill(packet.AsSpan(8, 12))','Hooks.Entropy(packet.AsSpan(8, 12))')
        if path.name=='TransportFactory.cs':
            text=replace_once(text,'try { await udp.JoinAsync(address, selectedPort, playerName, cancellationToken).ConfigureAwait(false); }','try { await Hooks.Join(udp, address, selectedPort, playerName, cancellationToken).ConfigureAwait(false); }')
            text=replace_once(text,'await _active.JoinAsync(address, port, playerName, cancellationToken).ConfigureAwait(false);','await Hooks.Join(_active, address, port, playerName, cancellationToken).ConfigureAwait(false);')
        (dest/path.name).write_text(text)
    text=(ROOT/'src/Allegiance.Core/Profiling/DelayHistogram.cs').read_text()
    text=text[:text.index('public readonly record struct DelayWindow')].replace('DelayHistogram','ScheduleDelayHistogram')
    (dest/'ScheduleDelayHistogram.cs').write_text(text)
if __name__=='__main__':main()
