using System.Reflection;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class P1126RadarIconTests
{
    private sealed class PromotedAssets : IAssetSource, IAssetContentRevision
    {
        public readonly Dictionary<string,byte[]> Files = new(StringComparer.Ordinal);
        public long ContentRevision { get; set; }
        public int Opens;
        public bool Exists(string name)=>Files.ContainsKey(name);
        public Stream OpenRead(string name) { Opens++; return new MemoryStream(Files[name],false); }
        public IEnumerable<string> Enumerate(string directory)=>Files.Keys;
    }
    [Fact]
    public void Missing_radar_icon_retries_once_after_verified_promotion_and_refreshes_case_index()
    {
        var assets=new PromotedAssets();
        using var icons=RadarIconTextures.Load(null!,assets,null);
        Assert.Null(icons.EnsureLoaded("latebmp")); Assert.Equal(1,icons.MissingCount);
        Assert.Null(icons.EnsureLoaded("latebmp")); Assert.Equal(1,icons.MissingCount);
        assets.Files["Latebmp.mdl"]="not a surface"u8.ToArray(); assets.ContentRevision++;
        Assert.Null(icons.EnsureLoaded("latebmp")); Assert.Equal(1,assets.Opens);
        Assert.Null(icons.EnsureLoaded("latebmp")); Assert.Equal(1,assets.Opens);
        // A later closure may replace an unavailable dependency. Retry only at
        // the same verified revision boundary as all other native art caches.
        assets.ContentRevision++;
        Assert.Null(icons.EnsureLoaded("latebmp")); Assert.Equal(2,assets.Opens);
    }
    [Fact]
    public void Successful_radar_surfaces_are_retained_across_other_pack_promotions()
    {
        var assets=new PromotedAssets();
        using var icons=RadarIconTextures.Load(null!,assets,null);
        var field=typeof(RadarIconTextures).GetField("_byStem",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var cache=(Dictionary<string,Microsoft.Xna.Framework.Graphics.Texture2D?>)field.GetValue(icons)!;
        // No device needed: Get/Peek only return this existing owned reference.
        var texture=(Microsoft.Xna.Framework.Graphics.Texture2D)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Microsoft.Xna.Framework.Graphics.Texture2D));
        GC.SuppressFinalize(texture); cache["knownbmp"]=texture;
        try {
            assets.ContentRevision++;
            Assert.Same(texture,icons.EnsureLoaded("knownbmp")); Assert.Same(texture,icons.Peek("knownbmp"));
            Assert.Equal(0,assets.Opens);
        } finally { cache.Clear(); }
    }
}
