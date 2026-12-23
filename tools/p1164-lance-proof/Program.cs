// P1164 — the Crystal Lance beam.
//   compare <out> [WxH]   the November prototype's own code and ours, same rounds, camera and frame time (see the csproj)
//   fire <out> [WxH]      the real client window against a loopback server: real trigger, real Lance rounds
//   stock <out> [WxH]     the stock core and a stock gun: the same frames drawn with the flag off, on, on and off
if (args is ["fire", var fireOut, ..]) return Fire.Run(fireOut, Size(args));
if (args is ["stock", var stockOut, ..]) return Fire.Run(stockOut, Size(args), stock: true);
#if LASER_PROTO
if (args is ["compare", var compareOut, ..]) { using var compare = new Compare(compareOut, Size(args)); compare.Run(); return compare.Failed ? 1 : 0; }
#endif
Console.Error.WriteLine("usage: p1164-lance-proof fire|stock|compare <output-directory> [WxH]  (compare needs -p:LaserProto=...)");
return 2;

static (int, int) Size(string[] args)
{
    if (args.Length < 3) return (1920, 1080);
    var parts = args[2].Split('x');
    return (int.Parse(parts[0]), int.Parse(parts[1]));
}
