using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
static class DockMath {
 static float F(JsonElement v)=>World.F(v);
 public static void Run(JsonElement c,Trace trace){
  var b=c.GetProperty("basis");var o=new Orientation();o.SetBasis(F(b[0]),F(b[1]),F(b[2]),F(b[3]),F(b[4]),F(b[5]),F(b[6]),F(b[7]),F(b[8]));
  var x=c.GetProperty("turn");var turn=new DockApproach.TurnState(F(x[0]),F(x[1]),F(x[2]),F(x[3]),F(x[4]),F(x[5]),F(x[6]),F(x[7]),F(x[8]));
  var step=new DockApproach.Step(c.GetProperty("mask").GetUInt32(),0,World.V(c.GetProperty("goal")),World.V(c.GetProperty("facing")));var velocity=World.V(c.GetProperty("velocity"));
  var result=DockApproach.Steer(step,Vector3.Zero,o,velocity,F(c.GetProperty("rest")),2,F(c.GetProperty("dt")),2,turn);
  var stop=c.GetProperty("stop");trace.Add("stopping",Trace.F(DockApproach.StoppingDistance(F(stop[0]),F(stop[1]),F(stop[2]),F(stop[3]),F(stop[4]))));
  trace.Add("math-steer",Trace.F(result.Yaw),Trace.F(result.Pitch),Trace.F(result.Roll),Trace.F(result.Throttle),DockApproach.MovementButtons(step,Vector3.Zero,o,velocity,turn),Trace.F(DockApproach.CosForward2(o,step.Facing)));
 }
}
