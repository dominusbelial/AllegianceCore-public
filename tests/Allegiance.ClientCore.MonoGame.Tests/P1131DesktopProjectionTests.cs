using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
namespace Allegiance.ClientCore.MonoGame.Tests;
public sealed class P1131DesktopProjectionTests
{
    [Fact]
    public void Shared_scalar_unproject_preserves_every_desktop_float_bit()
    {
        foreach(bool topDown in new[]{false,true})
        foreach(int width in new[]{800,1920})
        {
            var camera=new CommandCamera{TopDown=topDown};camera.Center(new(1500,-2000,500),10);camera.Step(.2f,.1f,.3f,.1f,.3f);
            var viewport=new Viewport(0,0,width,width==800?480:1080);
            var (view,projection,_)=camera.Matrices(viewport.AspectRatio);
            for(int x=0;x<=width;x+=17)
            foreach(int y in new[]{0,viewport.Height/2,viewport.Height})
            foreach(int z in new[]{0,1})
            {
                var source=new Vector3(x,y,z);
                var old=viewport.Unproject(source,projection,view,Matrix.Identity);
                var actual=CommandPointerProjection.Unproject(source,projection,view,viewport);
                Assert.Equal(BitConverter.SingleToInt32Bits(old.X),BitConverter.SingleToInt32Bits(actual.X));
                Assert.Equal(BitConverter.SingleToInt32Bits(old.Y),BitConverter.SingleToInt32Bits(actual.Y));
                Assert.Equal(BitConverter.SingleToInt32Bits(old.Z),BitConverter.SingleToInt32Bits(actual.Z));
            }
        }
    }
}
