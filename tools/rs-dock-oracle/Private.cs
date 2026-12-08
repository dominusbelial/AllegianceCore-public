using Allegiance.Core.Model;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
static class Private {
 public static void Catalog(string path){
  var f=IgcReader.ParseFile(path);var core=StaticCore.Load(f);var rows=new List<object>();int missing=0;
  object Geometry(HullLandingBayGeometry g)=>new{capitals=g.CapLandSlots,lands=g.LandSlots.Select(s=>s.Planes.Select(p=>new[]{new[]{p.Position.X,p.Position.Y,p.Position.Z},new[]{p.Direction.X,p.Direction.Y,p.Direction.Z}})),launches=g.LaunchSlots.Select(p=>new[]{new[]{p.Position.X,p.Position.Y,p.Position.Z},new[]{p.Direction.X,p.Direction.Y,p.Direction.Z}})};
  foreach(var r in f.Records.Where(r=>r.Type is IgcObjectType.HullType or IgcObjectType.StationType)){
   var raw=f.Body.Slice(r.PayloadOffset,r.Size);string model;float radius;bool station=r.Type==IgcObjectType.StationType;
   if(station){var t=DataStationTypeIGC.Decode(raw.Span);model=t.ModelName;radius=t.Radius;}
   else{var t=DataHullTypeIGC.Decode(raw.Span);if(!t.HasCapability(DataHullTypeIGC.HabmCarrier))continue;model=t.ModelName;radius=t.Length;}
   var file=Path.Combine(Path.GetDirectoryName(path)!,model+".cvh");if(!File.Exists(file)){missing++;continue;}
   var cvh=CvhReader.Parse(File.ReadAllText(file));var g=station?HullLandingBay.ReconstructStation(cvh,radius):HullLandingBay.Reconstruct(cvh,radius);
   if(g.LandSlots.Count==0)continue;
   rows.Add(new{kind=(int)r.Type,row=Convert.ToHexString(raw.Span),geometry=Geometry(g)});
  }
  Console.Write(JsonSerializer.Serialize(new{missingModels=missing,classes=rows}));
 }
}
