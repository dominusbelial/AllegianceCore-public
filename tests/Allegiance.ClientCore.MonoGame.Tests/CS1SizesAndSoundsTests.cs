using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Audio;
using Allegiance.Core.Model;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>CS1 — native's sizes of shots, chaff and flags (<c>WinTrek/trekigc.cpp:1707-1716</c>, <c>engine/context.cpp:211-224,2322-2336</c>),
/// the chaff look, the hum of a construction (<c>trekigc.cpp:1440-1442</c>) and the voice for each lost drone
/// (<c>clintlib/appmsg.cpp:2857-2897</c>). That looks A and B of the shots and laser cannons kept every pixel was shown with
/// <c>fx4-shot-proof same</c> on the builds before and after; here the numbers they start from are held.</summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class CS1SizesAndSoundsTests
{
    private static ProjectileVisual Shot(ProjectileVisualKind kind, float radius, float width = 0f) => new(kind, "", "f22", radius, 0f, width, 1f, 1f, 1f);

    // ── sizes ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1f)] [InlineData(2f)] [InlineData(35f)] [InlineData(50f)]
    public void A_round_decal_fits_in_the_circle_of_its_radius(float radius)
    {
        float half = radius * ProjectileSpriteRenderer.HalfExtentScale;
        Assert.Equal(radius / MathF.Sqrt(2f), half, 4);
        Assert.Equal(radius, new Vector2(half, half).Length(), 4);   // the corner, at any spin
        Assert.Equal(half, NativeDecalSize.RoundHalf(radius), 5);
    }

    [Fact]
    public void Chaff_and_flag_follow_the_same_rule()
    {
        // PCore001: radius 5 at the end of two seconds, 1 at the start (Igc/chaffigc.cpp:50,82-83).
        Assert.Equal(0.7071f, ChaffAnimation.CurrentRadius(0f, 2f, 5f) * ChaffRenderer.HalfExtentScale, 3);
        Assert.Equal(3.5355f, ChaffAnimation.CurrentRadius(2f, 2f, 5f) * ChaffRenderer.HalfExtentScale, 3);
        Assert.Equal(3.5355f, NativeTreasureRenderer.FlagHalf, 3);   // Igc/treasureIGC.cpp:193
        Assert.Equal(1f, MineRenderer.DecalHalfExtent);              // a scale of its own, effect/efgeo.cpp:75-84
    }

    [Theory]
    [InlineData(15f, 0.1f, 1.5f)]    // the Pulse Laser
    [InlineData(125f, 0.1f, 12.5f)]
    [InlineData(10f, 0.25f, 2.5f)]
    public void A_beams_width_is_a_share_of_its_length(float radius, float width, float half)
        => Assert.Equal(half, NativeDecalSize.BeamHalfWidth(Shot(ProjectileVisualKind.Directional, radius, width)), 4);

    [Fact]
    public void A_beam_without_a_width_keeps_the_ports_thin_line()
    {
        var visual = Shot(ProjectileVisualKind.Directional, 10f);
        Assert.Equal(visual.EffectiveWidth * 0.5f, NativeDecalSize.BeamHalfWidth(visual));
    }

    [Theory]
    [InlineData(1f, 0f, 0f)] [InlineData(0f, 0f, 1f)] [InlineData(0f, 1f, 0f)] [InlineData(0.3f, 0.9f, -0.4f)]
    public void A_beams_side_is_square_to_its_flight_and_upright(float x, float y, float z)
    {
        var flight = Vector3.Normalize(new Vector3(x, y, z));
        var side = ProjectileSpriteRenderer.BeamSide(flight);
        Assert.Equal(1f, side.Length(), 4);
        Assert.Equal(0f, Vector3.Dot(side, flight), 4);
        if (MathF.Abs(y) < 0.5f) Assert.True(MathF.Abs(side.Y) > 0.8f);
    }

    [Fact]
    public void The_new_shot_looks_have_natives_size_too()
    {
        var art = new ShotArt(new(1f, 0.5f, 0.1f), new(1f, 0.5f, 0.1f), 0.5f);
        Assert.Equal(0.7071f, ShotStyle.HalfPerRadius, 4);
        Assert.Equal(2f * 0.7071f * 0.5f, ShotStyle.Of(Shot(ProjectileVisualKind.Billboard, 2f), art)!.Value.Radius, 4);
    }

    // ── the look of chaff ───────────────────────────────────────────────

    [Fact]
    public void Classic_is_the_default_and_a_choice_survives_the_profile()
    {
        Assert.Equal(ChaffLook.Classic, ChaffGlints.Of(null));
        Assert.Equal(ChaffLook.Classic, ChaffGlints.Of(new VisualOptions()));
        Assert.DoesNotContain("chaff.look", JsonSerializer.Serialize(new VisualOptions()));
        var chosen = VisualOptions.Resolve(null, "chaff.look=a", out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(ChaffLook.Glints, ChaffGlints.Of(chosen));
        Assert.Equal(ChaffLook.Glints, ChaffGlints.Of(JsonSerializer.Deserialize<VisualOptions>("""{"chaff.look":"a"}""")));
        Assert.Equal(Enum.GetValues<ChaffLook>().Length, VisualFlags.Find(VisualFlags.ChaffLookKey)!.Choices!.Length);
    }

    private static ChaffView Chaff(float age, uint seed) => new(default, ChaffAnimation.CurrentRadius(age, 2f, 5f), "fxminebmp", ChaffAnimation.RollAngle(age), age, 2f, seed);

    [Theory]
    [InlineData(0.05f)] [InlineData(0.6f)]   // near, and 800 units away at 1080 lines
    public void Glints_stay_inside_the_old_picture_and_end_with_the_chaff(float unitsPerPixel)
    {
        for (uint seed = 1; seed < 60; seed++)
            for (float age = 0f; age <= 2f; age += 0.1f)
            {
                var chaff = Chaff(age, seed * 7919);
                for (int i = 0; i < ChaffGlints.Count; i++)
                {
                    var glint = ChaffGlints.At(chaff, i, unitsPerPixel);
                    Assert.True(glint.Offset.Length() + glint.Half <= ChaffGlints.ReachPerRadius * chaff.Radius * 1.001f);
                    Assert.InRange(glint.Light, 0f, 1f);
                    Assert.InRange(glint.Facing, 0f, 1f);
                    if (age is 0f || age >= 1.999f) Assert.Equal(0f, glint.Light, 2);
                }
            }
        Assert.Equal(ChaffGlints.At(Chaff(1f, 5), 3, 0.1f), ChaffGlints.At(Chaff(1f, 5), 3, 0.1f));
        Assert.NotEqual(ChaffGlints.At(Chaff(1f, 5), 3, 0.1f), ChaffGlints.At(Chaff(1f, 6), 3, 0.1f));
    }

    // ── the hum ─────────────────────────────────────────────────────────

    private static List<ConstructionSource> Sites(params (short Id, float Distance)[] sites)
        => sites.Select(s => new ConstructionSource(s.Id, new SimVec(s.Distance, 0f, 0f), s.Distance)).ToList();

    [Fact]
    public void A_hum_starts_once_follows_its_site_and_stops_once()
    {
        var planner = new ConstructionSoundPlanner();
        var start = Assert.Single(planner.Plan(Sites((3, 500f))));
        Assert.Equal((StationSoundAction.Start, (short)3, 500f), (start.Action, start.Id, start.At.X));
        for (int frame = 0; frame < 50; frame++)
        {
            var update = Assert.Single(planner.Plan(Sites((3, 400f - frame))));
            Assert.Equal((StationSoundAction.Update, 400f - frame), (update.Action, update.At.X));
        }
        Assert.Equal(StationSoundAction.Stop, Assert.Single(planner.Plan([])).Action);
        Assert.Empty(planner.Plan([]));
        Assert.Equal(StationSoundAction.Start, Assert.Single(planner.Plan(Sites((3, 1f)))).Action);
    }

    [Fact]
    public void Ten_constructors_are_ten_hums_and_a_crowd_keeps_the_nearest()
    {
        var planner = new ConstructionSoundPlanner();
        Assert.Equal(10, planner.Plan(Sites(Enumerable.Range(0, 10).Select(i => ((short)i, 100f * i)).ToArray())).Count(c => c.Action == StationSoundAction.Start));
        var many = Sites(Enumerable.Range(0, 40).Select(i => ((short)i, 4000f - 100f * i)).ToArray());
        planner.Plan(many);
        Assert.Equal(ConstructionSoundPlanner.MaxLoops, planner.Playing);
        Assert.All(many, s => Assert.True(s.Distance <= 100f * ConstructionSoundPlanner.MaxLoops));
        // Of all world loops together - rocks, stations, alephs, probes and these - the mix lets the loudest three sound.
        Assert.Equal(3, BattleMixRules.Cap(SoundCategory.WorldAmbient));
    }

    [Fact]
    public void Planning_makes_no_garbage()
    {
        var planner = new ConstructionSoundPlanner();
        var sites = Sites(Enumerable.Range(0, 10).Select(i => ((short)i, 100f * i)).ToArray());
        planner.Plan(sites); planner.Plan(sites);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 200; frame++) planner.Plan(sites);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void The_hum_has_natives_sound_and_reach()
    {
        var native = NativeSoundCatalog.Resolve(1110)!;
        Assert.Equal("buildSound", native.Name);
        Assert.Equal(["constructionsound"], native.Waves);
        Assert.Equal(1000f, Native3DMix.MinDistance(Native3DRole.Construction));   // sounddef.mdl:380
        Assert.Equal(ConstructionSoundPlanner.MaxVolume, ConstructionSoundPlanner.VolumeForDistance(0f));
        Assert.Equal(0f, ConstructionSoundPlanner.VolumeForDistance(1000f));
    }

    // ── a drone lost ────────────────────────────────────────────────────

    private static DataStationTypeIGC Type(short id, string builder, short sound) => default(DataStationTypeIGC) with { StationTypeId = id, BuilderName = builder, ConstructorDestroyedSound = sound };
    private static readonly Dictionary<short, DataStationTypeIGC> Types = new()
    {
        [500] = Type(500, "Refinery Constructor", 788), [4] = Type(4, "Refinery Constructor", 784), [5] = Type(5, "Outpost Constructor", 781),
    };

    [Theory]
    [InlineData(ClientSoundEventKind.MinerLost, "Miner 12", "vo_destroy_miner")]
    [InlineData(ClientSoundEventKind.CarrierLost, "Carrier 12", "vo_destroy_carrier")]
    [InlineData(ClientSoundEventKind.ConstructorLost, "Outpost Constructor12", "vo_destroy_outpost")]
    [InlineData(ClientSoundEventKind.ConstructorLost, "outpost constructor 12", "vo_destroy_outpost")]
    [InlineData(ClientSoundEventKind.ConstructorLost, "Refinery Constructor8", "vo_destroy_refinery")]
    [InlineData(ClientSoundEventKind.ConstructorLost, "Nobody 8", null)]
    [InlineData(ClientSoundEventKind.DroneLost, "Tower Layer 3", null)]
    public void Each_drone_has_its_own_voice(ClientSoundEventKind kind, string name, string? stem)
    {
        var cue = DroneLostSoundMap.Resolve(new(kind, 12, Name: name), Types, out bool beep);
        Assert.Equal(stem, cue?.Stem);
        Assert.Equal(kind == ClientSoundEventKind.DroneLost, beep);
        if (cue is not null) Assert.Equal(("MutexSal", true, true), (cue.Mutex, cue.SingleInstance, cue.Available));
    }

    [SkippableFact]
    public void Every_constructor_of_the_core_has_a_voice_that_ships()
    {
        string? art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        Skip.If(art is null || !File.Exists(Path.Combine(art, "PCore001.igc")), "no artwork");
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art!, "PCore001.igc")));
        foreach (var type in core.StationTypes.Values.Where(t => t.BuilderName.Length > 0))
            Assert.Equal(NativeVoiceCatalog.Sounds.GetValueOrDefault(type.ConstructorDestroyedSound),
                DroneLostSoundMap.Resolve(new(ClientSoundEventKind.ConstructorLost, 9, Name: type.BuilderName + 9), (IReadOnlyDictionary<short, DataStationTypeIGC>)core.StationTypes, out _));
    }

    [Fact]
    public void Voices_of_drones_lost_together_wait_for_each_other_and_do_not_pile_up()
    {
        var queue = new SerializedVoiceQueue();
        NativeVoiceCue Cue(short id) => NativeVoiceCatalog.Sounds[id];
        Assert.Equal("vo_destroy_miner", queue.Enqueue(Cue(1333), 0)?.Stem);
        for (int i = 0; i < 20; i++) { Assert.Null(queue.Enqueue(Cue(1333), 0.1)); Assert.Null(queue.Enqueue(Cue(1334), 0.1)); }
        Assert.Equal("vo_destroy_carrier", queue.Complete("MutexSal", 1)?.Stem);
        Assert.Null(queue.Complete("MutexSal", 2));
    }
}
