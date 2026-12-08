using System.Text.Json;
using Allegiance.Core;
static class CatalogOrders {
 public static void Run(string path){var f=IgcReader.ParseFile(path);Console.Write(JsonSerializer.Serialize(f.Records.Where(r=>r.Type is IgcObjectType.HullType or IgcObjectType.DroneType).Select(r=>new{kind=(int)r.Type,row=Convert.ToHexString(f.Body.Slice(r.PayloadOffset,r.Size).Span)})));}
}
