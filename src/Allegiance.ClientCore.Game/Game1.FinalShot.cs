using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// FS1/FS2 — the final shot (<c>visuals.finalShot</c>): when one event ends the match (a base falls, is captured or is built, a ship is destroyed,
/// a flag or an artifact comes home), its last seconds are shown again from outside before the result. It is played from the recording of the
/// match (MA-039) in a session of its own, while the real one stays connected and waits. A client only knows what happens in its own sector.
/// The server keeps the last seconds wherever the match can end (<see cref="FinalTape"/>): the skirmish's own always, another one with
/// <c>finalTape</c>. Without that there is no replay for a pilot who was somewhere else.
/// </summary>
public sealed partial class Game1
{
    private const double FinalShotPatience = 6, ServerTapePatience = 4;
    /// <summary>Stands for an answer that has not come; never completed.</summary>
    private static readonly TaskCompletionSource<FinalTape?> _serverTapeComes = new();

    private sealed class FinalShot(MatchReplay replay, ConnectionSession theatre, long at, FinalEvent what)
    {
        public readonly MatchReplay Replay = replay;
        public readonly ConnectionSession Theatre = theatre;
        /// <summary>When it happened, in the recording.</summary>
        public readonly long At = at;
        public readonly FinalEvent What = what;
        public readonly FinalShotCamera Camera = what.Kind switch
        {
            FinalEventKind.ShipDestroyed => new FinalKillCamera(ExplosionPresets.For(what.Blast).RadiusExplosion),
            FinalEventKind.BaseDestroyed => new FinalShotCamera(),
            FinalEventKind.BaseBuilt => new FinalShotCamera(FinalShotCamera.BuildFrom),
            _ => new FinalShotCamera(FinalShotCamera.DockFrom),
        };
        public ConnectionSession Live = null!;
        public Action Restore = static () => { };
        /// <summary>The base, or the place where the ship was last seen.</summary>
        public Vector3 Base;
        /// <summary>How far the ship was drawn from where it blew up, when it did: a drawn ship lags a little.</summary>
        public Vector3? Slip;
        public ExplosionEntity? Blast;
        public float BaseRadius;
        public string Line = "";
        public ExternalView View;
        /// <summary>It was in another sector: the server's tape of it, and how much of it has been shown.</summary>
        public ServerTapeView? Tape;
        /// <summary>The player's own ship is gone with the event and there is no tape: from then on the clock runs alone.</summary>
        public bool Alone, EventShown;
        public short Sector = what.Sector;
        public double Time => (Replay.PositionMicroseconds - At) / 1e6;
    }

    private sealed class ServerTapeView(FinalTape tape, long happened)
    {
        private int _next;
        private bool _done;
        public FinalTape Tape => tape;
        public void Play(ConnectionSession theatre, MatchReplay clock, long to)
        {
            lock (theatre.Gate)
            {
                for (; _next < tape.Frames.Length; _next++)
                {
                    long at = happened + (long)((tape.Frames[_next].At - tape.At) * 1e6);
                    if (at > to) break;
                    if (at < clock.PositionMicroseconds) continue;   // the player's own recording has shown it
                    clock.Pass(theatre, at);
                    if (!_done && tape.Frames[_next].At >= tape.At) { _done = true; theatre.World.ApplyTapeEvent(tape.What, tape.Base); }
                    theatre.World.ApplySectorTape(tape.Sector, tape.Frames[_next], clock.PositionMicroseconds / 1000);
                }
                clock.Pass(theatre, to);
            }
        }
    }

    private FinalShot? _finalShot;
    private Task<MatchReplay?>? _finalShotOpening;
    private (FinalShot Shot, Task Work)? _finalShotWinding;
    private bool _finalShotAsked, _recorderIsForFinalShot;
    private double _finalShotUntil, _serverTapeUntil;
    private Task<FinalTape?>? _serverTape;   // from a server elsewhere
    private static string FinalShotFolder => Path.Combine(Path.GetTempPath(), $"allegiance-final-shot-{Environment.ProcessId}");

    private bool FinalShotOn => _visuals?.IsOn(VisualFlags.FinalShotKey) == true && !VrRequested;
    /// <summary>The result waits while the replay is made ready and while it runs.</summary>
    private bool ResultWaitsForFinalShot => _finalShot is not null || _finalShotOpening is not null || _finalShotWinding is not null;

    /// <summary>True: the replay is on, and this frame belongs to it.</summary>
    private bool UpdateFinalShot(ref GameTime gameTime)
    {
        if (_finalShot is { } shot) { PlayFinalShot(shot, ref gameTime); return true; }
        if (_session.World.GameOverResult is null) { DropFinalShot(); _finalShotAsked = false; return false; }
        if (!_finalShotAsked)
        {
            _finalShotAsked = true;
            if (!FinalShotOn || Rewatching || LocalSpectating || _matchRecorder is not { } recorder || _recordedSession != _session) return false;
            _finalShotUntil = _nowSeconds + FinalShotPatience;
            _serverTape = null;
            string version = InstalledClientVersion;
            _finalShotOpening = Task.Run(() => OpenFinalShot(recorder, version));
        }
        if (!ResultWaitsForFinalShot) return false;
        if (_nowSeconds > _finalShotUntil) { Console.WriteLine("[final-shot] not ready in time"); DropFinalShot(); return false; }
        if (_finalShotOpening is { IsCompleted: true } opened)
        {
            _finalShotOpening = null;
            if (opened.IsCompletedSuccessfully && opened.Result is { } replay) WindFinalShot(replay);
        }
        if (_finalShotWinding is { } waiting && _skirmish is null) ReceiveServerTape(waiting.Shot.What.Subject);
        if (_finalShotWinding is { Work.IsCompleted: true } wound && (_serverTape is null or { IsCompleted: true } || _nowSeconds > _serverTapeUntil))
        {
            _finalShotWinding = null;
            if (!wound.Work.IsCompletedSuccessfully) { _ = wound.Work.Exception; CloseFinalShot(wound.Shot, "the recording could not be played"); }
            else BeginFinalShot(wound.Shot);
        }
        return _finalShot is not null;   // nothing else of this frame may see the replay's session
    }

    /// <summary>The recorder closes the file in the background when the match is over.</summary>
    private static async Task<MatchReplay?> OpenFinalShot(MatchRecorder recorder, string version)
    {
        for (int i = 0; i < 50; i++, await Task.Delay(100).ConfigureAwait(false))
        {
            if (recorder.State != MatchRecorderState.Waiting || recorder.LastFile is not { } path) continue;
            try { return new MatchReplay(path, version); }
            catch (MatchRecordingRefusedException) { }   // its head is written last
        }
        return null;
    }

    /// <summary>Play a session of its own up to just before the end, without a picture or a sound.</summary>
    private void WindFinalShot(MatchReplay replay)
    {
        if (replay.Decided is not { } decided)
        {
            replay.Dispose();
            return;   // won in another way
        }
        try { replay.CheckCore(ResolveAssetMissionCore); }
        catch (MatchRecordingRefusedException) { replay.Dispose(); return; }
        var theatre = NewSession();
        WireSession(theatre);
        theatre.World.OwnEchoDropPredicate = static (_, _, _, _) => false;   // as in StartRewatchSession
        theatre.World.ReckonOwnShip = true;
        replay.Tail = (long)(FinalShotCamera.After * 1e6);
        if (_skirmish is null)
        {
            _session.AskFinalTape(decided.What.Subject);
            _serverTape = _serverTapeComes.Task;
            _serverTapeUntil = Math.Min(_nowSeconds + ServerTapePatience, _finalShotUntil - 0.5);
        }
        long to = Math.Max(0, decided.At - (long)(FinalShotCamera.Before * 1e6));
        _finalShotWinding = (new(replay, theatre, decided.At, decided.What), Task.Run(() =>
        {
            for (long at = 0; at < to;)
            {
                at = Math.Min(at + 500_000, to);
                replay.AdvanceTo(theatre, at);
                lock (theatre.Gate) ForgetRewatchEvents(theatre.World, at / 1000);
            }
        }));
    }

    private void BeginFinalShot(FinalShot shot)
    {
        string? why = null;
        lock (shot.Theatre.Gate)
        {
            var world = shot.Theatre.World;
            var what = shot.What;
            bool here = PlayerIsAt(world, shot), leaves = world.MyShipId is { } mine && what.EndsFlightOf(mine);
            // The player's own recording ends for this sector in the very moment that is to be shown; the server's does not.
            if (!here || leaves) FollowTape(shot, showOwn: true);
            shot.Alone = shot.Tape is null && leaves;
            if (shot.Tape is null && !here)
                why = $"you were in another sector (it happened in {shot.Sector}, you in {(world.MyShipId is { } i && world.Ships.TryGetValue(i, out var s) ? s.StationId >= 0 ? "a hangar" : s.SectorId : "none")})";
            else if (!PlaceFinalShot(world, shot)) why = "the place was never seen";
            else
            {
                string pilot = what.ActorName.Length == 0 && world.Ships.TryGetValue(world.TapeShip(what.Actor), out var winner) ? winner.CharacterName ?? "" : what.ActorName;
                string thing = what.SubjectName.Length == 0 && what.OfBase && world.Stations.TryGetValue(what.Subject, out var named) ? named.Name ?? "" : what.SubjectName;
                shot.Line = (what with { ActorName = pilot, SubjectName = thing }).WithShownNames().Line();
            }
        }
        if (why is not null) { CloseFinalShot(shot, why); return; }

        SilenceWorldAmbientLoops();
        var before = (_state, _cameraMode, _directorActive, _freeCamActive, _orbitCamActive, _dockedActive, _investActive, _teleportActive,
            _briefingDismissed, _ownShipPrediction, _spectatorFollowId, _throttle);
        shot.Restore = () => (_state, _cameraMode, _directorActive, _freeCamActive, _orbitCamActive, _dockedActive, _investActive, _teleportActive,
            _briefingDismissed, _ownShipPrediction, _spectatorFollowId, _throttle) = before;
        shot.Live = _session;
        _session = shot.Theatre;
        _rewatch = shot.Replay;                    // the drawing asks it for the time and for the poses
        _rewatchMicroseconds = shot.Replay.PositionMicroseconds;
        _state = ClientState.Flying;
        _cameraMode = CameraMode.Chase;            // the own hull is drawn too
        _directorActive = true;                    // no HUD
        _freeCamActive = _orbitCamActive = _dockedActive = _investActive = _teleportActive = _ownShipPrediction = false;
        _spectatorFollowId = -1;
        _briefingDismissed = true;
        _camSmoothInit = false;
        _rewatchKeys = Keyboard.GetState();
        _rewatchMouse = Mouse.GetState();
        _finalShot = shot;
        Console.WriteLine($"[final-shot] {shot.Line}{(shot.Tape is null ? "" : ", seen by the server")}");
    }

    private static bool PlayerIsAt(ClientWorld world, FinalShot shot)
    {
        if (shot.Sector < 0 && world.Stations.TryGetValue(shot.What.Subject, out var station)) shot.Sector = station.ClusterId;   // a server from before FS2
        return world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own) && own.StationId < 0 && own.SectorId == shot.Sector;
    }

    /// <summary>Where to look, before the first picture. False: nobody knows.</summary>
    private bool PlaceFinalShot(ClientWorld world, FinalShot shot)
    {
        var what = shot.What;
        if (what.Kind == FinalEventKind.ShipDestroyed)
        {
            shot.Base = PoseConverter.ToXna(what.Position);
            shot.BaseRadius = what.Radius;
            return true;
        }
        if (world.Stations.TryGetValue(what.Subject, out var station) && station.Position is { Length: 3 })
        {
            shot.Base = PoseConverter.ToXna(Vec(station.Position));
            shot.BaseRadius = _shopCatalog?.StationTypes is { } types && types.TryGetValue(station.StationTypeId, out var type) && type.Radius > 0f ? type.Radius : 100f;
            return true;
        }
        shot.Base = PoseConverter.ToXna(what.Position);
        shot.BaseRadius = what.Radius > 0f ? what.Radius : 100f;
        return what.Sector >= 0;   // one that is not built yet, or that this side never saw
    }

    /// <summary>From here on show what the server saw. False: there is no such tape.</summary>
    private bool FollowTape(FinalShot shot, bool showOwn = false)
    {
        var tape = _skirmish is { } own ? own.DecidedTape() : _serverTape is { IsCompletedSuccessfully: true } came ? came.Result : null;
        if (tape is not { Frames.Length: > 0 } || tape.What.Kind != shot.What.Kind || tape.What.Subject != shot.What.Subject) return false;
        shot.Theatre.World.EnterSectorTape(tape, showOwn);
        shot.Tape = new(tape, shot.At);
        if (shot.Sector < 0) shot.Sector = tape.Sector;
        if (_finalShot is not null) Console.WriteLine($"[final-shot] you left at {shot.Time:0.0} s; the server's view goes on");
        return true;
    }

    /// <summary>The answer of a server elsewhere is unpacked in the background.</summary>
    private void ReceiveServerTape(short subject)
    {
        if (_serverTape != _serverTapeComes.Task) return;
        byte[] packed;
        lock (_session.Gate)
        {
            if (_session.World.FinalTapeAnswer is not { } answer || answer.Subject != subject) return;
            packed = answer.Packed;
        }
        _serverTape = packed.Length == 0 ? Task.FromResult<FinalTape?>(null) : Task.Run(() =>
        {
            try { return FinalTape.Unpack(packed); }
            catch (InvalidDataException e) { Console.WriteLine($"[final-shot] the server's tape cannot be read: {e.Message}"); return null; }
        });
        Console.WriteLine($"[final-shot] the server's tape: {packed.Length} bytes");
    }

    private void PlayFinalShot(FinalShot shot, ref GameTime gameTime)
    {
        var keys = Keyboard.GetState();
        var mouse = Mouse.GetState();
        // Any new key or click ends it; the keys that hide the HUD or take a picture do not.
        bool skip = IsActive && (keys.GetPressedKeys().Any(k => !_rewatchKeys.IsKeyDown(k) && k is not (Keys.LeftControl or Keys.RightControl or Keys.LeftAlt
                or Keys.RightAlt or Keys.LeftShift or Keys.RightShift or Keys.PrintScreen or (>= Keys.F1 and <= Keys.F24)))
            || mouse.LeftButton == ButtonState.Pressed && _rewatchMouse.LeftButton == ButtonState.Released);
        _rewatchKeys = keys;
        _rewatchMouse = mouse;
        if (KeyOf("Quit").Matches(keys)) { Exit(); return; }
        double elapsed = gameTime.ElapsedGameTime.TotalSeconds, seconds = elapsed * FinalShotCamera.Rate(shot.Time);
        if (skip || shot.Time >= FinalShotCamera.After || shot.Live.World.GameOverResult is null) { EndFinalShot(); return; }   // over, or a new match has begun
        _rewatchMicroseconds += seconds * 1e6;
        if (shot.Tape is { } other) other.Play(shot.Theatre, shot.Replay, (long)_rewatchMicroseconds);
        else if (shot.Alone && _rewatchMicroseconds >= shot.At) PlayAlone(shot);
        else
            try { shot.Replay.AdvanceTo(shot.Theatre, (long)_rewatchMicroseconds); }
            catch (MatchRecordingRefusedException) { EndFinalShot(); return; }
        // The player went home before the base fell, or into the next sector: their recording goes on there.
        if (shot.Tape is null && !shot.EventShown)
        {
            bool stays;
            lock (shot.Theatre.Gate) stays = PlayerIsAt(shot.Theatre.World, shot) || FollowTape(shot);
            if (!stays) { EndFinalShot(); return; }
        }
        _directorActive = true;
        PlayRewatchFrame(ref gameTime, seconds, elapsed);
    }

    /// <summary>The recording goes on where the player was sent; the picture stays.</summary>
    private void PlayAlone(FinalShot shot)
    {
        if (!shot.EventShown)
        {
            shot.EventShown = true;
            try { shot.Replay.AdvanceTo(shot.Theatre, shot.At - 1); }
            catch (MatchRecordingRefusedException) { EndFinalShot(); return; }
            shot.Replay.Pass(shot.Theatre, shot.At);
            lock (shot.Theatre.Gate) shot.Theatre.World.ShowEventWithoutTape(shot.What);
        }
        shot.Replay.Pass(shot.Theatre, (long)_rewatchMicroseconds);
    }

    /// <summary>Back to the real match, with its result.</summary>
    private void EndFinalShot()
    {
        if (_finalShot is not { } shot) return;
        _finalShot = null;
        _rewatch = null;
        SilenceWorldAmbientLoops();
        _session = shot.Live;
        shot.Restore();
        _camSmoothInit = false;
        CloseFinalShot(shot, null);
    }

    private static void CloseFinalShot(FinalShot shot, string? why)
    {
        if (why is not null) Console.WriteLine($"[final-shot] none: {why}");
        shot.Replay.Dispose();
        shot.Theatre.Dispose();
    }

    /// <summary>A new match has begun, or it took too long: whatever is still being made ready is thrown away when it is.</summary>
    private void DropFinalShot()
    {
        _finalShotOpening?.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result?.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
        _finalShotOpening = null;
        if (_finalShotWinding is not { } winding) return;
        _finalShotWinding = null;
        winding.Work.ContinueWith(t => { _ = t.Exception; CloseFinalShot(winding.Shot, null); }, TaskScheduler.Default);
    }

    private static void DeleteFinalShotFiles()
    {
        try { if (Directory.Exists(FinalShotFolder)) Directory.Delete(FinalShotFolder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private (Matrix View, Matrix Proj, Vector3 Eye) FinalShotView(FinalShot shot, float aspect, float dt)
    {
        FinalShotCamera.Scene scene;
        lock (shot.Theatre.Gate)
        {
            var world = shot.Theatre.World;
            Vector3? ship = null, missile = null;
            float radius = 25f;
            short actor = world.TapeShip(shot.What.Actor), subject = world.TapeShip(shot.What.Subject);
            bool hunts = shot.What.Kind == FinalEventKind.ShipDestroyed;
            if (Flying(actor) is { } winner)
            {
                ship = winner.At;
                if (winner.Length > 0f) radius = winner.Length * 0.5f;
            }
            // The ship that is hit is where it is seen; from the hit on, where it blew up. The fireball drifts on with its speed.
            if (hunts)
                if (shot.Time < 0) { if (Flying(subject) is { } prey) shot.Base = prey.At; }
                else
                {
                    // The fireball starts where the ship was last drawn, which is not quite where the server had it.
                    var seen = shot.Blast ??= BlastOf(shot.What);
                    float age = seen is null ? (float)shot.Time : Math.Max(0, ClientNowMilliseconds - seen.ReceivedLocalMs) * 0.001f;
                    var fire = PoseConverter.ToXna(seen is null ? shot.What.Position + shot.What.Velocity * age : seen.Position + seen.Velocity * age);
                    shot.Slip ??= Vector3.Distance(shot.Base, fire) < 200f ? shot.Base - fire : Vector3.Zero;
                    shot.Base = fire + shot.Slip.Value * MathHelper.Clamp(1f - (float)shot.Time / 0.4f, 0f, 1f);
                }
            // The first of its missiles that is still on its way.
            MissileEntity? first = null;
            foreach (var m in world.Missiles.Values)
                if (m.LauncherId == actor && m.TargetId == subject && m.TargetType == (hunts ? Allegiance.Core.IgcObjectType.Ship : Allegiance.Core.IgcObjectType.Station)
                    && (first is null || Vector3.DistanceSquared(PoseConverter.ToXna(m.Position), shot.Base) < Vector3.DistanceSquared(PoseConverter.ToXna(first.Position), shot.Base)))
                    first = m;
            if (first is not null) missile = PoseConverter.ToXna(_missileMotion.Shown(first.MissileId, first.Position));
            scene = new(shot.Base, shot.BaseRadius, ship, radius, missile);

            (Vector3 At, float Length)? Flying(short id) => world.Ships.TryGetValue(id, out var one) && one is { StationId: < 0, IsDead: false, IsGone: false } && one.Latest is { } update
                ? (PoseConverter.ToXna(RemoteShipDrawPose(world, id, update, one).Position), HullLength(one.HullId)) : null;
        }
        shot.View = shot.Camera.Step(shot.Time, dt, scene);
        return (shot.View.View(), Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(ExternalCameras.DefaultFovDegrees), aspect, 3f, ExternalCameras.FarPlane), shot.View.Eye);
    }

    /// <summary>The explosion of the ship that was destroyed, as it is drawn.</summary>
    private ExplosionEntity? BlastOf(FinalEvent what) => _sceneExplosions
        .Where(b => b.ClusterId == what.Sector && b.Type == what.Blast && (b.ShipId == what.Subject || (b.Position - what.Position).Length() < 150f))
        .MinBy(b => (b.Position - what.Position).Length());

    private void DrawFinalShotLine(FinalShot shot)
    {
        if (_hideHud || _hudHidden) return;
        float w = GraphicsDevice.Viewport.Width, h = GraphicsDevice.Viewport.Height;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
        try
        {
            Centre(_hudBig, "FINAL SHOT", h * 0.07f, Color.White);
            Centre(_hudSmall, RecordingsScreenModel.Ascii(shot.Line), h * 0.07f + _hudBig.LineSpacing, HudInk.Of(new Color(200, 215, 215)));
        }
        finally { _spriteBatch.End(); }

        void Centre(SpriteFont font, string text, float y, Color ink)
        {
            var at = new Vector2(MathF.Round((w - font.MeasureString(text).X) / 2f), y);
            _spriteBatch.DrawString(font, text, at + new Vector2(2f, 2f), Color.Black * 0.7f);
            _spriteBatch.DrawString(font, text, at, ink);
        }
    }
}
