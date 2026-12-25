using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>DF1 — the red light at the edges of the screen when the own ship is hit (<c>visuals.damageFlash.look</c>).</summary>
public class DF1DamageFlashTests
{
    [Fact]
    public void Edge_light_is_the_default_and_every_choice_reaches_the_frame()
    {
        Assert.Equal(DamageFlashLook.Edge, DamageGlow.Look(null));
        var options = new VisualOptions();
        Assert.Equal(DamageFlashLook.Edge, DamageGlow.Look(options));
        foreach (var (look, frame) in new (DamageFlashLook, float?)[] { (DamageFlashLook.Full, null), (DamageFlashLook.Edge, 0.6f), (DamageFlashLook.Off, 0f) })
        {
            options.SetChoice(VisualFlags.DamageFlashLookKey, (int)look);
            Assert.Equal(look, DamageGlow.Look(options));
            Assert.Equal(frame, DamageGlow.ForFrame(look, 0.6f));
            Assert.Equal(look.ToString().ToLowerInvariant(), VisualFlags.Find(VisualFlags.DamageFlashLookKey)!.Choices![(int)look]);
        }
    }

    [Fact]
    public void Middle_of_the_screen_stays_clear()
    {
        for (float x = -0.55f; x <= 0.55f; x += 0.05f)
            for (float y = -0.55f; y <= 0.55f; y += 0.05f)
                Assert.Equal(0f, DamageGlow.At(x, y));
        Assert.InRange(DamageGlow.At(1f, 0f), 0.4f, 0.8f);
        Assert.Equal(DamageGlow.At(1f, 0f), DamageGlow.At(0f, -1f));
        Assert.True(DamageGlow.At(1f, 1f) > 0.99f);
    }

    [Fact]
    public void A_hit_rises_fast_fades_smoothly_and_ends()
    {
        var t = new DamageFlashTracker();
        t.Update(0f, 1f, 1f);
        Assert.Equal(0f, t.Glow(0f));
        t.Update(10f, 0.9f, 1f);
        float strength = DamageFlashTracker.HitStrength(0.1f, 0f), last = strength;
        Assert.Equal(strength, t.Glow(10.1f), 3);
        for (float now = 10.16f; now < 13f; now += 1 / 60f)
        {
            float glow = t.Glow(now);
            Assert.InRange(last - glow, -0.0001f, 0.06f);
            last = glow;
        }
        Assert.Equal(0f, last);
    }

    [Fact]
    public void Steady_fire_is_a_steady_light_and_never_grows_past_its_strongest_hit()
    {
        var t = new DamageFlashTracker();
        float shield = 1f;
        t.Update(0f, 1f, shield);
        float low = 1f, high = 0f;
        for (int frame = 1; frame < 240; frame++)
        {
            float now = frame / 60f;
            if (frame % 6 == 0) shield -= 0.01f;   // ten small hits a second
            t.Update(now, 1f, shield);
            if (now < 0.5f) continue;
            low = MathF.Min(low, t.Glow(now)); high = MathF.Max(high, t.Glow(now));
        }
        Assert.InRange(high - low, 0f, 0.03f);
        Assert.InRange(high, DamageFlashTracker.GlowFloor, 0.4f);
    }

    [Fact]
    public void Harder_hits_are_brighter_and_docking_is_no_hit()
    {
        Assert.True(DamageFlashTracker.HitStrength(0.1f, 0f) > DamageFlashTracker.HitStrength(0f, 0.1f));
        Assert.Equal(DamageFlashTracker.GlowFloor, DamageFlashTracker.HitStrength(0f, 0f));
        Assert.Equal(1f, DamageFlashTracker.HitStrength(1f, 1f));
        var t = new DamageFlashTracker();
        t.Update(0f, 1f, 1f);
        t.ResetBaseline();
        t.Update(1f, 0.2f, 0f);
        Assert.Equal(0f, t.Glow(1.1f));
    }
}
