using System.Reflection;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.Browser.Tests;

internal static class BoosterFixture
{
    /// <summary>A ship that holds the booster key also burns, as with fuel in the tank.</summary>
    public static Ship WithFuel(this Ship ship)
    {
        float power = (ship.StateM & ShipControlState.AfterburnerButton) != 0 ? 1f : 0f;
        typeof(Ship).GetField("_afterburnerPower", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ship, power);
        return ship;
    }
}
