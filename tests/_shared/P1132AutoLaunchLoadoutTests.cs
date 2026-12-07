using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class P1132AutoLaunchLoadoutTests
{
    [Fact]
    public void No_catalogue_or_unconfirmed_wallet_cannot_trigger_an_automatic_purchase()
    {
        Assert.False(AutoLaunchLoadout.SelectDefault(new ShopModel(ShopCatalog.Empty, -1, [], 0)));
        Assert.False(AutoLaunchLoadout.SelectDefault(new ShopModel(ShopCatalog.Empty, -1, [], null)));
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void AutoProof_empty_named_numeric_and_unknown_tokens_keep_existing_navigation()
    {
        Require.Artwork();
        var all = TechTreeBitMask.FromBytes(Enumerable.Repeat((byte)255, TechTreeBitMask.ByteCount).ToArray());
        var catalog = ShopCatalog.TryLoad(ExternalPaths.Resolve(ExternalResourceKind.Artwork))!.FilteredFor([], all);
        var first = catalog.Hulls[0];
        var target = catalog.Hulls.First(h => h.HullId != first.HullId);
        var shop = new ShopModel(catalog, first.HullId, [], 100000);
        shop.ApplyDefaultLoadout();
        var original = shop.ChosenParts.ToArray();
        Assert.True(AutoLaunchLoadout.SelectRequested(shop, ""));
        Assert.Equal(first.HullId, shop.EffectiveHullId); Assert.Equal(original, shop.ChosenParts);
        Assert.False(AutoLaunchLoadout.SelectRequested(shop, "unknown hull"));
        Assert.Equal(first.HullId, shop.EffectiveHullId); Assert.Equal(original, shop.ChosenParts);
        Assert.True(AutoLaunchLoadout.SelectRequested(shop, target.Name.ToLowerInvariant()));
        Assert.Equal(target.HullId, shop.EffectiveHullId);
        Assert.True(AutoLaunchLoadout.SelectRequested(shop, first.HullId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(first.HullId, shop.EffectiveHullId);
    }
}
