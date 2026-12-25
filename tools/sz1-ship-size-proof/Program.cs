// SZ1 — the size every ship is drawn at.
//
//   sz1-ship-size-proof table [CSV]
//       Every hull of the stock core: the size the client drew before SZ1, the size it draws now and native's, and how far
//       each gun point is from the gun of the drawn model. "Now" is read from the client's own loaded models. Needs a GL
//       context. Exits 1 when a hull is not at native's size.
//   sz1-ship-size-proof pictures OUT_DIR WIDTHxHEIGHT [scene,...]
//       The real flight window: single ships from a fixed camera, and rounds held at the points they are fired from.
//   sz1-ship-size-proof inspect OUT_DIR WIDTHxHEIGHT [model,...]
//       The real hull inspector, with the wire box of the hull's length.
//   sz1-ship-size-proof sheet OUT.jpg CELL_WIDTH COLUMNS picture.png[@ZOOM]...
//       One contact sheet, row by row, each picture cut to its middle 4:3.
//
// SZ1_VISUALS sets visual flags, as --visuals does: ships.fullDetail=off for the distance levels.
// Run from the repository root, on a display: xvfb-run -a -s "-screen 0 1920x1080x24", ALSOFT_DRIVERS=null.
using System.Globalization;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string work = Path.Combine(Path.GetTempPath(), "sz1-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(work);
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
try
{
    if (args is ["table", ..]) return SizeTable.Run(args.Length > 1 ? args[1] : null);
    if (args is ["pictures", var output, var size, ..]) return Pictures.Run(output, Size(size), args.Length > 3 ? args[3].Split(',') : null);
    if (args is ["inspect", var shots, var window, ..]) return Inspect.Run(shots, Size(window), args.Length > 3 ? args[3] : "fig30");
    if (args is ["sheet", var sheet, var cell, var columns, .. var pictures]) { using var maker = new Sheet(sheet, int.Parse(cell), int.Parse(columns), pictures); maker.Run(); return 0; }
    Console.Error.WriteLine("usage: sz1-ship-size-proof table [csv] | pictures|inspect <output-directory> WxH [...]");
    return 2;
}
finally { Directory.Delete(work, recursive: true); }

static (int, int) Size(string text) => (int.Parse(text.Split('x')[0]), int.Parse(text.Split('x')[1]));
