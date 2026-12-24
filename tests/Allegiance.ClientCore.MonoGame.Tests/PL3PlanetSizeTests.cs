using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core.Sim;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// PL3 — the planet picture's size in the older skies. Native scales the unit
/// square (<c>engine/geometry.cpp:563-583</c>) by <c>planetRadius</c> and
/// stands it 400 from the camera (<c>effect/efimage.cpp:515-525</c>,
/// <c>Igc/clusterIGC.cpp:45-58</c>), so the half-angle is
/// <c>atan(planetRadius / 400)</c>. The older tiers draw the picture through
/// <see cref="PlanetPoster"/>, which used to draw it at
/// <c>planetRadius / 100 * 5</c> degrees half-angle — about 2.8 times too
/// small at the usual radius 125. These tests pin the native angle for radii
/// 50, 125 and 200, the agreement with the painted worlds'
/// <see cref="PlanetLook.NativeHalfAngle"/>, and that the direction rule
/// (<c>clusterIGC.cpp:44-57</c> via <see cref="NativeSkyMath.PlanetDirection"/>)
/// is unchanged by the size fix.
/// </summary>
public class PL3PlanetSizeTests
{
    /// <summary>The native formula, written out here independently of the port.</summary>
    private static float NativeHalfAngle(float radius) => MathF.Atan(radius / 400f);

    private static float Degrees(float radians) => radians * 180f / MathF.PI;

    [Theory]
    [InlineData((byte)50)]
    [InlineData((byte)125)]
    [InlineData((byte)200)]
    public void PlanetHalfAngle_MatchesTheNativeSquareAtDistance400(byte radius)
    {
        float expected = NativeHalfAngle(radius);
        float actual = PlanetPoster.PlanetHalfAngle(radius);
        Assert.Equal(expected, actual, 6);
    }

    [Theory]
    [InlineData((byte)50, 7.125)]
    [InlineData((byte)125, 17.354)]
    [InlineData((byte)200, 26.565)]
    public void PlanetHalfAngle_DegreesAreTheNativeWidths(byte radius, float expectedDegrees)
    {
        // radius 125 → 34.71° wide (the brief's "about 34 degrees").
        Assert.Equal(expectedDegrees, Degrees(PlanetPoster.PlanetHalfAngle(radius)), 3);
    }

    [Theory]
    [InlineData((byte)50)]
    [InlineData((byte)125)]
    [InlineData((byte)200)]
    public void PlanetHalfAngle_IsNotTheOldTooSmallFormula(byte radius)
    {
        float old = radius / 100f * 5f;   // the pre-PL3 degrees half-angle
        float newDegrees = Degrees(PlanetPoster.PlanetHalfAngle(radius));
        Assert.True(newDegrees > old * 2.5f,
            $"radius {radius}: {newDegrees:F2}° should be the native angle, not ~{old:F2}°");
    }

    [Theory]
    [InlineData((byte)50)]
    [InlineData((byte)125)]
    [InlineData((byte)200)]
    public void PlanetHalfAngle_AgreesWithThePaintedWorldsRule(byte radius)
    {
        Assert.Equal(PlanetLook.NativeHalfAngle(radius), PlanetPoster.PlanetHalfAngle(radius), 6);
    }

    [Fact]
    public void PlanetDirection_IsUnchangedByTheSizeFix()
    {
        // The m2xspiderw sectors carry planetSinLatitude 40, planetLongitude 100
        // (Igc/clusterIGC.cpp:44-57: sinLat = byte/240 − 0.5,
        // lon = byte/240·2π, position = (cos lon·cos lat, sin lon·cos lat, sin lat)).
        byte sinLatitude = 40, longitude = 100;
        float sinLat = sinLatitude / 240f - 0.5f;
        float cosLat = MathF.Sqrt(1f - sinLat * sinLat);
        float lon = longitude / 240f * (2f * MathF.PI);
        var expected = new NativeSkyMath.Vector3Unit(
            MathF.Cos(lon) * cosLat, MathF.Sin(lon) * cosLat, sinLat);

        var actual = NativeSkyMath.PlanetDirection(sinLatitude, longitude);

        Assert.Equal(expected.X, actual.X, 5);
        Assert.Equal(expected.Y, actual.Y, 5);
        Assert.Equal(expected.Z, actual.Z, 5);
        // The direction stays a unit vector whatever the picture's size.
        float len = MathF.Sqrt(actual.X * actual.X + actual.Y * actual.Y + actual.Z * actual.Z);
        Assert.Equal(1f, len, 4);
    }
}