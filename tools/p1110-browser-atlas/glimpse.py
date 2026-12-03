"""Scratch-only P1110c timers and optional saved-source baseline replacement."""
from pathlib import Path


def prepare(repo: Path, source_root: Path, out: Path):
    r = source_root / 'src/Allegiance.ClientCore.Game/Rendering'
    # All hooks are deliberately scratch-only and run in both proof generations.
    helper='''namespace Allegiance.ClientCore.MonoGame.Rendering;
    internal static class GlimpseTrace
    {
        internal static string Phase = "main";
        internal static T Time<T>(string name, System.Func<T> action) { long t = System.Diagnostics.Stopwatch.GetTimestamp(); try { return action(); } finally { Note(name, t); } }
        internal static void Note(string name, long t) => System.Console.WriteLine("[p1110-layer] c-" + Phase + "-" + name + " " + System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
    }
    '''
    (out/'GlimpseTrace.cs').write_text(helper)
    planet=(r/'PlanetPoster.cs').read_text()
    for old,new in [
     ('NativeStationTexture.Decode(_gd, _assets, mdlStem)', 'GlimpseTrace.Time("planet-decode:" + planetName, () => NativeStationTexture.Decode(_gd, _assets, mdlStem))'),
     ('MdlTextureDecoder.ToPremultipliedRgba(mdlTex, 10)', 'GlimpseTrace.Time("planet-premultiply:" + planetName, () => MdlTextureDecoder.ToPremultipliedRgba(mdlTex, 10))'),
     ('NativeStationTexture.Upload(_gd, mdlTex.Width, mdlTex.Height, rgba)', 'GlimpseTrace.Time("planet-upload:" + planetName, () => NativeStationTexture.Upload(_gd, mdlTex.Width, mdlTex.Height, rgba))')]:
     assert old in planet; planet=planet.replace(old,new)
    (out/'PlanetPoster.cs').write_text(planet)
    moon=(r/'MoonRenderer.cs').read_text().replace('src.GetData(cols);','long readStart = System.Diagnostics.Stopwatch.GetTimestamp();\n        src.GetData(cols); GlimpseTrace.Note("moon-readback", readStart);')
    moon=moon.replace('var rgba = GenerateLitDisc(cols, w, h, right, up, dir, _towardLight, Ambient);','var rgba = GlimpseTrace.Time("moon-generate", () => GenerateLitDisc(cols, w, h, right, up, dir, _towardLight, Ambient));')
    moon=moon.replace('var outCols = new Color[w * h];','long uploadStart = System.Diagnostics.Stopwatch.GetTimestamp();\n        var outCols = new Color[w * h];').replace('disc.SetData(outCols);','disc.SetData(outCols); GlimpseTrace.Note("moon-upload", uploadStart);')
    (out/'MoonRenderer.cs').write_text(moon)
    # Time the actual SetCluster body (including early cache returns).
    original=(r/'BlackSkyRenderer.cs').read_text(); s=original.index('    public void SetCluster('); o=original.index('{',s); depth=1;e=o+1
    while depth:
     depth+=(original[e]=='{')-(original[e]=='}');e+=1
    endtext=original[o+1:e-1]
    wrapped='''\n        long clusterStart = System.Diagnostics.Stopwatch.GetTimestamp();
            try {'''+endtext+'''
            } finally { GlimpseTrace.Note("set-cluster:" + cluster.ClusterId + ":" + cluster.Name + ":" + cluster.PlanetName + ":moons=" + Allegiance.Core.Rendering.SpaceObjectMath.MoonCount(cluster.ClusterId), clusterStart); }
        '''
    sky=original[:o+1]+wrapped+original[e-1:]
    (out/'BlackSkyRenderer.cs').write_text(sky)
    glimpse=(r/'AlephGlimpseRenderer.cs').read_text()
    glimpse=glimpse.replace('        if (e is null)\n', '''        GlimpseTrace.Phase = "destination";
            long glimpseStart = System.Diagnostics.Stopwatch.GetTimestamp();
            if (e is null)
    ''')
    glimpse=glimpse.replace('        sky.Draw(view, proj, Vector3.Zero, new SpaceVisualFrame(Visuals, 0, true, AdvanceHistory: false));','''        long drawStart = System.Diagnostics.Stopwatch.GetTimestamp();
            sky.Draw(view, proj, Vector3.Zero, new SpaceVisualFrame(Visuals, 0, true, AdvanceHistory: false));
            GlimpseTrace.Note("glimpse-draw:" + destSector, drawStart);''')
    glimpse=glimpse.replace('        e.Cluster = destCluster;','        GlimpseTrace.Note("glimpse-total:" + destSector, glimpseStart);\n        e.Cluster = destCluster;')
    glimpse=glimpse.replace('sky.SetCluster(currentCluster);','{ GlimpseTrace.Phase = "restore"; sky.SetCluster(currentCluster); GlimpseTrace.Phase = "main"; }')
    (out/'AlephGlimpseRenderer.cs').write_text(glimpse)
    paths = [out / (name + '.cs') for name in ['GlimpseTrace', 'PlanetPoster', 'MoonRenderer', 'BlackSkyRenderer', 'AlephGlimpseRenderer']]
    removes = ['../Allegiance.ClientCore.Game/Rendering/' + name + '.cs' for name in ['PlanetPoster', 'MoonRenderer', 'BlackSkyRenderer', 'AlephGlimpseRenderer']]
    if source_root != repo:
        for name in ['Game1.Scene.cs', 'Game1.Sectors.cs', 'Assets/SectorTexturePool.cs']:
            saved = source_root / 'src/Allegiance.ClientCore.Game.Browser' / name
            if not saved.is_file():
                raise FileNotFoundError(saved)
            paths.append(saved)
            removes.append(name)
    return paths, removes
