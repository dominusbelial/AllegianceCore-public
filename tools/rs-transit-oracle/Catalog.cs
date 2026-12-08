using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Collision;
static class Catalog {
 public static void Run(string path){
  var f=IgcReader.ParseFile(path);var dir=Path.GetDirectoryName(path)!;
  object? Geometry(DataStationTypeIGC t){var model=Path.Combine(dir,t.ModelName+".cvh");if(!File.Exists(model))return null;var g=HullLandingBay.ReconstructStation(CvhReader.Parse(File.ReadAllText(model)),t.Radius);return new{capitals=g.CapLandSlots,lands=g.LandSlots.Select(s=>s.Planes.Select(p=>new[]{new[]{p.Position.X,p.Position.Y,p.Position.Z},new[]{p.Direction.X,p.Direction.Y,p.Direction.Z}})),launches=g.LaunchSlots.Select(p=>new[]{new[]{p.Position.X,p.Position.Y,p.Position.Z},new[]{p.Direction.X,p.Direction.Y,p.Direction.Z}})};}
  var classes=f.Records.Where(r=>r.Type is IgcObjectType.HullType or IgcObjectType.StationType or IgcObjectType.ProbeType).Select(r=>{
   var row=f.Body.Slice(r.PayloadOffset,r.Size).ToArray();object? geometry=r.Type==IgcObjectType.StationType?Geometry(DataStationTypeIGC.Decode(row)):null;
   return new{kind=(int)r.Type,row=Convert.ToHexString(row),geometry};
  }).ToArray();
  var listed=File.ReadAllLines(Path.Combine(dir,"maps.txt")).Skip(1).Select(line=>line.Split(',')).Where(fields=>fields.Length>=3).Select(fields=>fields[2].Trim()+".igc").ToArray();
  var allFiles=Directory.EnumerateFiles(dir).Where(p=>string.Equals(Path.GetExtension(p),".igc",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
  int missing=listed.Count(name=>!allFiles.Any(p=>string.Equals(Path.GetFileName(p),name,StringComparison.OrdinalIgnoreCase)));
  var maps=new List<object>();foreach(var file in allFiles){
   var data=IgcReader.ParseFile(file);var rows=data.Records.Where(r=>r.Type==IgcObjectType.Warp).Select(r=>Convert.ToHexString(data.Body.Slice(r.PayloadOffset,r.Size).Span)).ToArray();if(rows.Length>0)maps.Add(new{rows});
  }
  Console.Write(JsonSerializer.Serialize(new{classes,maps,igcFiles=allFiles.Length,catalogEntries=listed.Length,missingCatalogFiles=missing}));
 }
}
