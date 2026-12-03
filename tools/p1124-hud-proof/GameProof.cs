// Scratch-publish partial only; prepare.py selects it through an MSBuild overlay.
using Allegiance.ClientCore.MonoGame.Rendering;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    public bool ReviewC1Enabled { get; set; } = true;
    public void ReviewOrderDesktop()
    {
        var world = _session.World;
        var pilot = world.Ships.Values.Single(s => s.CharacterName == "mcp-P1124-HUD");
        var station = world.Stations.Values.First(s => s.SideId == world.MySideId);
        _session.SendChat("", Allegiance.Core.Sim.ChatTarget.Individual, pilot.ShipId,
            commandId: Allegiance.Core.Wire.OrderChange.CidDefend, objectModel: true,
            oidTarget: station.StationId, otTarget: (short)Allegiance.Core.IgcObjectType.Station);
    }

    public object ReviewHudInfo()
    {
        var world = _session.World;
        var own = world.Ships[world.MyShipId!.Value];
        var inventory = own.Latest is { } up && HudInventoryPaneBuilder.ShouldBuild(_consolePanes.Inventory, own.StationId >= 0, own.IsDead)
            ? BuildInventoryPane(own, up) : null;
        var info = CaptureHudInfo(inventory);
        _flightMinimap.Capture(world, _shopCatalog, world.MyShipId, (long)(_nowSeconds * 1000));
        return new
        {
            utc = DateTimeOffset.UtcNow, own.SectorId, own.StationId,
            info.ConsoleText, info.Notices, info.Cargo, info.Parts, info.Clock, info.Countdown,
            info.Inventory, info.InventoryVisible, info.InventorySlide, gameStateVisible = _consolePanes.GameState,
            map = _flightMinimap.Sites, viewport = new { GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height },
            allocated = GC.GetTotalAllocatedBytes(false), FlightFrames
        };
    }
}
