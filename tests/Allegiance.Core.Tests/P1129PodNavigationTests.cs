using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
namespace Allegiance.Core.Tests;
[Collection(AllocationMeasurementCollection.Name)]
public sealed class P1129PodNavigationTests
{
    private static Dictionary<short,DataWarpIGC> Warps() => new()
    {
        [1]=new(1,2,50,"","","Near",[10,0,0],[0,0,1],[0,0,0],1,10),
        [2]=new(2,1,50,"","","Exit near",[1000,0,0],[0,0,1],[0,0,0],1,20),
        [3]=new(3,4,50,"","","Far",[100,0,0],[0,0,1],[0,0,0],1,10),
        [4]=new(4,3,50,"","","Exit far",[0,0,0],[0,0,1],[0,0,0],1,20),
    };
    [Fact]
    public void Retained_workspace_matches_original_API_after_movement_destination_and_topology_changes()
    {
        var warps=Warps();var workspace=new PodReturnNavigation.Workspace();
        foreach(var home in new short[]{10,20,99,20})
            foreach(Vector3? destination in new Vector3?[]{null,Vector3.Zero,new(1200,0,0)})
                for(int x=-20;x<150;x+=7)
                    Assert.Equal(PodReturnNavigation.NextWarp(warps,10,home,new(x,0,0),destination),
                        PodReturnNavigation.NextWarp(warps,10,home,new(x,0,0),destination,workspace));
        warps.Remove(2);
        Assert.Equal(PodReturnNavigation.NextWarp(warps,10,20,Vector3.Zero,Vector3.Zero),
            PodReturnNavigation.NextWarp(warps,10,20,Vector3.Zero,Vector3.Zero,workspace));
        warps.Clear();Assert.Null(PodReturnNavigation.NextWarp(warps,10,20,Vector3.Zero,null,workspace));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Warm_routes_allocate_zero_even_when_the_pod_moves(bool destination)
    {
        var warps=Warps();var workspace=new PodReturnNavigation.Workspace();
        Vector3? home=destination?Vector3.Zero:null;
        for(int i=0;i<1000;i++)_ = PodReturnNavigation.NextWarp(warps,10,20,new(i,0,0),home,workspace);
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<1000;i++)_ = PodReturnNavigation.NextWarp(warps,10,20,new(i,0,0),home,workspace);
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0,allocated);
    }
}
