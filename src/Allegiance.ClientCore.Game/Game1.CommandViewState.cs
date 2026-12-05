using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    // Only a server-confirmed docked sector preview changes the drawn cluster.
    private short RenderSector(short ownSector) => _benchmark is not null && _benchViewSector is { } benchmarkSector ? benchmarkSector : LocalSpectating ? _skirmishCamera.SectorId : _cameraMode == CameraMode.Command && CommandViewerDocked
        ? _session.World.ViewedClusterId ?? ownSector : ownSector;
    private bool PointerOverStarmap(MouseState mouse)
    {
        if (_minimapExpanded) return true;
        if (_directorActive) return false;
        var vp = GraphicsDevice.Viewport;
        var (x, y, w, h) = MinimapGeometry.CornerPanel(vp.Width, vp.Height);
        return mouse.X >= x && mouse.X <= x + w && mouse.Y >= y && mouse.Y <= y + h;
    }


    private CommandGridRenderer? _commandGridRenderer;
    private void DrawCommandGrid(Matrix view, Matrix projection, Vector3 eye)
    {
        if (!CommandGridRenderer.IsVisible(_commandGridVisible, _cameraMode == CameraMode.Command)) return;
        var objects = new List<Vector3>();
        if (_frame.Identity.Reference is null) return;
        foreach (var (id, pose) in _poses)
            if (_frame.DrawShips.Contains(id)) objects.Add(PoseConverter.ToXna(pose.Position));
        foreach (var station in _frame.Stations.Values) objects.Add(PoseConverter.ToXna(Vec(station.Position)));
        foreach (var asteroid in _frame.Asteroids.Values) objects.Add(PoseConverter.ToXna(Vec(asteroid.Position)));
        foreach (var warp in _frame.Warps) objects.Add(PoseConverter.ToXna(Vec(warp.Position)));
        _commandGridRenderer ??= new CommandGridRenderer(GraphicsDevice);
        _commandGridRenderer.Draw(objects, view, projection, eye);
    }


}
