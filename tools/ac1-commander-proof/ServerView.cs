using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Allegiance.SinglePlayer;

/// <summary>What the server itself says about money and command, read from its own log lines and state, so the time line is the server's and
/// not the client's.</summary>
sealed partial class ServerView : TextWriter
{
    private readonly TextWriter _out = Console.Out;
    private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
    private readonly StringBuilder _line = new();
    private readonly ConcurrentQueue<(double At, string Text)> _log = new();
    public readonly List<(double At, string Who, string What, long Spent)> Purchases = [];
    private double _zero;
    private short? _leader;
    private readonly Dictionary<short, string> _names = [];
    private readonly Dictionary<int, string> _buckets = [];

    public ServerView() => Console.SetOut(this);
    public override Encoding Encoding => Encoding.UTF8;
    public double Now => _watch.Elapsed.TotalSeconds - _zero;
    public void Begin() => _zero = _watch.Elapsed.TotalSeconds;
    public void Say(string text) => _out.WriteLine($"{Now,6:F2} s  {text}");
    public override void Write(char value) { lock (_line) { if (value == '\n') Flushed(); else if (value != '\r') _line.Append(value); } }
    public override void Write(string? value) { lock (_line) foreach (char c in value ?? "") Write(c); }
    public override void WriteLine(string? value) { lock (_line) { _line.Append(value); Flushed(); } }
    private void Flushed() { _log.Enqueue((_watch.Elapsed.TotalSeconds, _line.ToString())); _line.Clear(); }

    [GeneratedRegex(@"\[bucketdonate\].*player (\d+) donated .*into bucket (\d+) -> spent (\d+)")] private static partial Regex Bought();
    private string Name(short ship) => _names.GetValueOrDefault(ship, "ship " + ship);

    /// <summary>The purchases since the last look, and the server's team leader when it changed.</summary>
    public void Look(SkirmishHost host, short side)
    {
        var (leader, donors, own) = host.OnSimulation(s =>
        {
            foreach (var live in s.Ships) _names[live.Ship.Id] = live.Ship.Name;
            if (_buckets.Count == 0) foreach (var b in s.Missions[0].Sides[side].Buckets) _buckets[b.Id] = b.Name;
            return (s.Missions[0].Sides[side].LeaderShipId, s.Ships.Where(l => l.Ship.SideId == side && l.Wallet?.AutoDonateTarget is not null)
                .GroupBy(l => l.Wallet.AutoDonateTarget!.Id).Select(g => $"{g.Count()} give their pay to {Name(g.Key)}").ToArray(),
                s.Ships.Where(l => l.Ship.SideId == side).Select(l => l.Ship.Id).ToHashSet());
        });
        while (_log.TryDequeue(out var entry))
        {
            if (entry.Text.StartsWith("[ai-commander]")) _out.WriteLine($"{entry.At - _zero,6:F2} s  {entry.Text}");
            if (Bought().Match(entry.Text) is not { Success: true } m || !own.Contains(short.Parse(m.Groups[1].Value))) continue;
            string who = Name(short.Parse(m.Groups[1].Value)), what = _buckets.GetValueOrDefault(int.Parse(m.Groups[2].Value), "bucket " + m.Groups[2].Value);
            long spent = long.Parse(m.Groups[3].Value);
            Purchases.Add((entry.At - _zero, who, what, spent));
            _out.WriteLine($"{entry.At - _zero,6:F2} s      {who} pays {spent} for {what}");
        }
        if (leader == _leader) return;
        _leader = leader;
        Say($"    the server's team leader is {(leader is { } id ? Name(id) : "nobody")}; {string.Join(", ", donors)}");
    }

    public string Leader => _leader is { } id ? Name(id) : "";
    public bool LeaderIsBotCommander => Leader.StartsWith("research-cmd0-", StringComparison.Ordinal);

    public void Money(SkirmishHost host, short side) =>
        Say("    money: " + string.Join(", ", host.OnSimulation(s => s.Ships.Where(l => l.Ship.SideId == side && l.Wallet is { Money: > 0 })
            .OrderByDescending(l => l.Wallet.Money).Take(3).Select(l => $"{l.Ship.Name} {l.Wallet.Money}").ToArray())));
}
