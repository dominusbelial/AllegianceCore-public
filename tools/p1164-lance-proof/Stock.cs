using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

static partial class Fire
{
    /// <summary>
    /// Stock guns must not change. Holds the fire key for the same time with the flag off and on and counts the
    /// rounds; then, while rounds are in the air, stops the draw clock and draws one frame with the flag off, on,
    /// on and off. A few HUD pixels ease on wall time and change by themselves; the others may not follow the flag.
    /// </summary>
    private sealed class Stock(Game1 game, string output) : DrawableGameComponent(game), IProof
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const int Frames = 8;
        private const double Hold = 3, Rest = 2;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly long[] _received = new long[3];     // flag off, flag on, pixel phase
        private double _begin, _lastCompare;
        private long _before = -1;
        private int _phase, _compared, _moving, _changed, _mostRounds;
        private bool _drawing;
        public bool Failed { get; private set; }

        private T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
        private void Set(string name, object? value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
        private double Now => _watch.Elapsed.TotalSeconds;
        private void Flag(bool on) => Get<VisualOptions>("_visuals").SetToggle(VisualFlags.CrystalLanceKey, on);

        public override void Update(GameTime time)
        {
            if (Now > 100) { Console.WriteLine("[p1164] FAIL timed out"); Failed = true; game.Exit(); return; }
            if (Get<object>("_state").ToString() != "Flying") return;
            var session = Get<ConnectionSession>("_session");
            lock (session.Gate)
            {
                var world = session.World;
                if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
                if (_begin == 0)
                {
                    _begin = Now + 4;
                    Set("_briefingDismissed", true);
                    Console.WriteLine($"[p1164] flying stock hull {own.HullId}, parts {string.Join(',', own.Loadout?.Select(p => p.PartId) ?? [])}");
                }
                Set("_throttle", -1f);
                double t = Now - _begin;
                if (t < 0) return;
                Flag(_phase == 1);
                if (_before < 0) _before = world.Diag.TotalReceived;
                if (_phase == 2 && _compared < Frames) (_begin, t) = (Math.Max(_begin, Now - 2), Math.Min(t, 2));
                Script.Press(t < Hold);
                if (t >= Hold + Rest)
                {
                    _received[_phase] = world.Diag.TotalReceived - _before;
                    (_before, _begin) = (-1, Now);
                    if (++_phase < 3) return;
                    bool good = _compared == Frames && _changed == 0 && _moving < 50 * Frames && _received[0] > 0 && Math.Abs(_received[0] - _received[1]) <= .1 * _received[0];
                    Console.WriteLine($"[p1164] stock gun: key held {Hold}s: {_received[0]} rounds with the flag off, {_received[1]} with it on");
                    Console.WriteLine($"[p1164] {_compared} frames with up to {_mostRounds} rounds drawn, each flag off, on, on, off: {_changed} pixels follow the flag; {_moving} change by themselves");
                    Console.WriteLine(good ? "P1164_STOCK_PASS" : "P1164_STOCK_FAIL");
                    Failed = !good;
                    game.Exit();
                }
            }
        }

        public override void Draw(GameTime gameTime)
        {
            if (_drawing || _begin == 0 || _phase != 2 || _compared >= Frames) return;
            double t = Now - _begin;
            var session = Get<ConnectionSession>("_session");
            if (t < 1 || t > Hold || Now - _lastCompare < .1) return;
            _lastCompare = Now;
            _drawing = true;
            // The benchmark's replay clock, stopped at this moment, holds every draw at the same time.
            var field = typeof(Game1).GetField("_benchReplay", Hidden)!;
            object clock = RuntimeHelpers.GetUninitializedObject(field.FieldType);
            field.FieldType.GetField("<Frame>k__BackingField", Hidden)!.SetValue(clock, (int)(Environment.TickCount64 * 60 / 1000));
            try
            {
                lock (session.Gate)
                {
                    field.SetValue(game, clock);
                    Shoot(false); Shoot(false);      // let per-frame state settle
                    int rounds = Get<System.Collections.ICollection>("_drawBolts").Count;    // ours are a local echo
                    if (rounds == 0) return;
                    _mostRounds = Math.Max(_mostRounds, rounds);
                    var off = Shoot(false);
                    var on = Shoot(true);
                    var onAgain = Shoot(true);
                    var again = Shoot(false);       // off, on, on, off also catches what flickers every second frame
                    _compared++;
                    for (int i = 0; i < off.Length; i++)
                    {
                        if (off[i] != again[i] || on[i] != onAgain[i]) _moving++;     // HUD easing on wall time
                        else if (off[i] != on[i]) _changed++;
                    }
                    if (_compared == 1) { Save("stock-flag-off", again); Save("stock-flag-on", on); }
                }
            }
            finally { field.SetValue(game, null); Flag(_phase == 1); _drawing = false; }
        }

        private Color[] Shoot(bool on)
        {
            Flag(on);
            typeof(Game1).GetMethod("Draw", Hidden, [typeof(GameTime)])!.Invoke(game, [new GameTime()]);
            var pp = game.GraphicsDevice.PresentationParameters;
            var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
            game.GraphicsDevice.GetBackBufferData(pixels);
            return pixels;
        }

        private void Save(string name, Color[] pixels)
        {
            var pp = game.GraphicsDevice.PresentationParameters;
            for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
            using var texture = new Texture2D(game.GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
            texture.SetData(pixels);
            using var file = File.Create(Path.Combine(output, $"{name}-{texture.Width}x{texture.Height}.png"));
            texture.SaveAsPng(file, texture.Width, texture.Height);
        }
    }
}
