using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Session;

/// <summary>AP1B — what the brain is busy with. <paramref name="Name"/> is empty between two key moments; <paramref name="Doing"/> is the
/// text for the player's screen. The ship or station it is about is -1 when there is none.</summary>
public sealed record PilotMoment(string Name, string Doing, short Ship, short Station)
{
    public static readonly PilotMoment Nothing = new("", "", -1, -1);
}

/// <summary>AP1D — the order of a person that the AI pilot carries out, or that waits for its turn.</summary>
public sealed record PilotOrder(QueuedCommandState Command, string Giver, string Text);

/// <summary>
/// AP1 — the player's session lent to a bot brain on another thread (the AI pilot). Port addition, no native counterpart.
/// <para>The brain drives a <see cref="ConnectionSession"/> as every bot does, but what it does goes two ways. Its CONTROLS never
/// reach the wire: <see cref="ConnectionSession.CommandControls"/> leaves them here, and the game reads them in its own flight step
/// (<see cref="TryRead"/>), so prediction, poses and the server's checks are those of the player's ship. Its other messages (missile,
/// chaff, target, purchase and launch) go out through the same methods the player's keys use, but only while the lease is valid.</para>
/// <para><see cref="Revoke"/> ends it at once and for good: when it returns, nothing the brain still does reaches the server, also not
/// from the middle of a decision. A new hand-over takes a new lease.</para>
/// </summary>
public sealed class PilotLease
{
    /// <summary>The lease the current thread works under. Null on every thread but the brain's.</summary>
    [ThreadStatic] private static PilotLease? _current;
    public static PilotLease? Current => _current;

    private sealed record Order(ControlData Controls, int StateM, long At);

    private readonly object _small = new();   // only for the few copies below; never held while calling anything
    private readonly List<HullHitEntity> _hits = [];
    private readonly Orientation _facing = new(), _turret = new();
    private Vector3 _position, _velocity;
    private short _ship = -1;
    private bool _turretKnown;
    private Order? _order;
    private long _beat;
    private int _target = -1, _dropped;
    private volatile bool _valid = true;

    internal PilotLease(ConnectionSession session) => Session = session;

    public ConnectionSession Session { get; }
    public bool Valid => _valid;
    /// <summary>Messages the brain wanted to send after the end.</summary>
    public int Dropped => Volatile.Read(ref _dropped);

    /// <summary>The brain's thread, for as long as the scope lives.</summary>
    public Scope Enter() => new(this);
    public readonly struct Scope : IDisposable
    {
        private readonly PilotLease? _before;
        internal Scope(PilotLease lease) { _before = _current; _current = lease; }
        public void Dispose() => _current = _before;
    }

    /// <summary>The end. Waits for a message that is being sent right now, so that none can follow.</summary>
    public void Revoke()
    {
        _valid = false;
        lock (Session.Gate) Volatile.Write(ref _order, null);
    }

    /// <summary>AP1D — what only the person may do, whoever asks for it: spend or give money, hand on the command, the team or the ship, leave.</summary>
    private static bool OnlyThePerson(byte[] packet)
    {
        foreach (var message in FedPacket.Unpack(packet))
            if (FedMessageHeader.Read(message).Fmid is PlayerDonate.Fmid or AutoDonate.Fmid or BucketDonate.Fmid or RequestMoney.Fmid or SetTeamLeader.Fmid
                or PromoteRequest.Fmid or PositionReq.Fmid or QuitMission.Fmid or QuitSide.Fmid or Vote.Fmid) return true;
        return false;
    }

    /// <summary>Under the session's gate: may the current thread send on this session?</summary>
    internal static bool MaySend(ConnectionSession session, byte[]? packet = null)
    {
        if (_current is not { } lease) return true;                       // the game itself
        if (lease._valid && ReferenceEquals(lease.Session, session) && (packet is null || !OnlyThePerson(packet))) return true;
        Interlocked.Increment(ref lease._dropped);
        return false;
    }

    // ---- brain to game ----

    internal void Put(ControlData controls, int stateM)
    {
        var order = new Order(controls, stateM, Environment.TickCount64);
        lock (Session.Gate) if (_valid) Volatile.Write(ref _order, order);
    }

    /// <summary>The brain is alive. Without a new order it means "go on like that", as the server reads a bot's silence.</summary>
    public void Beat(short? target, PilotMoment? moment = null, PilotOrder? order = null, short next = -1)
    {
        _next = next;
        _openOrder = order;
        if (moment is not null && moment != _moment) _moment = moment;
        Volatile.Write(ref _target, target ?? -1);
        Volatile.Write(ref _beat, Environment.TickCount64);
    }

    private volatile PilotMoment _moment = PilotMoment.Nothing;
    /// <summary>AP1B — what the ship is doing, for the line and the director camera.</summary>
    public PilotMoment Moment => _moment;

    private volatile short _next = -1;
    /// <summary>DH1 — the next sector on the way of the ship; -1 when it stays where it is.</summary>
    public short NextSector => _next;

    private volatile PilotOrder? _openOrder;
    /// <summary>AP1D — a person's order that is not done yet. After the end it stays as it was then.</summary>
    public PilotOrder? OpenOrder => _openOrder;

    /// <summary>The ship the brain attacks.</summary>
    public short? Target { get { int id = Volatile.Read(ref _target); return id < 0 ? null : (short)id; } }

    /// <summary>After so long without a sign of the brain the stick goes to the middle.</summary>
    public const long SilentMs = 1000;
    /// <summary>After so long without a new order the trigger and the booster are let go.</summary>
    public const long TriggerMs = 400;
    private const int Triggers = ShipControlState.WeaponsMask | ShipControlState.AfterburnerButton | ShipControlState.MissileFire;

    /// <summary>What the ship does in this frame. False: the brain has not said anything yet, or is silent for too long; then the
    /// ship holds its course and speed and does not fire.</summary>
    public bool TryRead(long now, out ControlData controls, out int stateM)
    {
        (controls, stateM) = (default, 0);
        if (!_valid || Volatile.Read(ref _order) is not { } order || now - Volatile.Read(ref _beat) > SilentMs) return false;
        controls = order.Controls;
        stateM = now - order.At > TriggerMs ? order.StateM & ~Triggers : order.StateM;
        return true;
    }

    // ---- game to brain ----

    private static void Copy(Orientation from, Orientation to)
    {
        var (x, y, z) = (from.GetRight(), from.GetUp(), from.GetBackward());
        to.SetBasis(x.X, x.Y, x.Z, y.X, y.Y, y.Z, z.X, z.Y, z.Z);
    }

    /// <summary>Where the player's own prediction has the ship: fresher than what comes back from the server.</summary>
    public void ShowPose(short ship, Vector3 position, Vector3 velocity, Orientation orientation)
    {
        lock (_small)
        {
            (_ship, _position, _velocity) = (ship, position, velocity);
            Copy(orientation, _facing);
        }
    }

    public void HidePose() { lock (_small) _ship = -1; }

    /// <summary>Copies the pose into <paramref name="facing"/>; false while the ship is not flying.</summary>
    public bool TryPose(Orientation facing, out short ship, out Vector3 position, out Vector3 velocity)
    {
        lock (_small)
        {
            (ship, position, velocity) = (_ship, _position, _velocity);
            Copy(_facing, facing);
            return ship >= 0;
        }
    }

    /// <summary>Where the gunner's turret points on the player's screen; null when no turret is manned.</summary>
    public void ShowTurret(Orientation? facing)
    {
        lock (_small)
        {
            _turretKnown = facing is not null;
            if (facing is not null) Copy(facing, _turret);
        }
    }

    public bool TryTurret(Orientation facing)
    {
        lock (_small)
        {
            if (_turretKnown) Copy(_turret, facing);
            return _turretKnown;
        }
    }

    private const int MostHits = 256;

    /// <summary>The game takes the hits out of the world for its sparks; the brain reads in this copy who shoots at it.</summary>
    public void ShowHits(IReadOnlyList<HullHitEntity> hits)
    {
        if (hits.Count == 0 || !_valid) return;
        lock (_small)
            for (int i = 0; i < hits.Count && _hits.Count < MostHits; i++) _hits.Add(hits[i]);
    }

    public List<HullHitEntity> TakeHits()
    {
        lock (_small)
        {
            var hits = new List<HullHitEntity>(_hits);
            _hits.Clear();
            return hits;
        }
    }
}

public sealed partial class ConnectionSession
{
    /// <summary>AP1 — lends this session to a bot brain. The game ends it with <see cref="PilotLease.Revoke"/>.</summary>
    public PilotLease LendToPilot() => new(this);
}
