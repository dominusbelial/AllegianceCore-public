using System.Text.Json;
using Allegiance.Core;
static class CatalogEcon {
 public static void Run(string path){var file=IgcReader.ParseFile(path);Console.Write(JsonSerializer.Serialize(file.Records.Where(r=>r.Type is IgcObjectType.Constants or IgcObjectType.HullType or IgcObjectType.DroneType or IgcObjectType.StationType or IgcObjectType.MineType or IgcObjectType.ProbeType).Select(r=>new{kind=(int)r.Type,row=Convert.ToHexString(file.Body.Slice(r.PayloadOffset,r.Size).Span)})));}
}
