// RZ1 — asteroids at native's size, and the utl19 miner at the size of its hit shape.
//
//   rz1-rock-size-proof table [CSV]          every rock model: old, drawn and native size, and the gap to the hit shape (needs GL)
//   rz1-rock-size-proof levels               every model in the artwork with a level of detail over 10 % larger than its closest mesh
//   rz1-rock-size-proof maps [SEEDS]         generated maps: how many drawn rocks cut into a station, an aleph or a rock
//   rz1-rock-size-proof shots OUT_DIR WxH [kinds|miner]   pictures from fixed cameras, through the real Game1 frame loop
//   rz1-rock-size-proof cost WxH [SECONDS]   frame time with 120 rocks in view
//   rz1-rock-size-proof sheet OUT.jpg CELL_WIDTH COLUMNS picture.png[@ZOOM]...
//
// It names nothing that RZ1 added, so a copy built before the change gives the "before" side. Run from the repository
// root on a display. ALLEGIANCE_REMODEL_PACK_PATH adds the remodelled rocks to `shots`.
using System.Globalization;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string work = Path.Combine(Path.GetTempPath(), "rz1-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(work);
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(work, "hud.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
try
{
    switch (args)
    {
        case ["table", ..]: return Sizes.Table(args.ElementAtOrDefault(1));
        case ["levels"]: return Sizes.Levels();
        case ["maps", ..]: return Maps.Run(int.Parse(args.ElementAtOrDefault(1) ?? "6"));
        case ["shots", var folder, var size]: return Scenes.Shots(work, folder, size);
        case ["shots", var folder, var size, var only]: return Scenes.Shots(work, folder, size, only);
        case ["cost", var size, ..]: return Scenes.Cost(work, size, double.Parse(args.ElementAtOrDefault(2) ?? "15"));
        case ["sheet", var sheet, var cell, var columns, .. var pictures]:
            using (var maker = new Sheet(sheet, int.Parse(cell), int.Parse(columns), pictures)) maker.Run();
            return 0;
        default: Console.Error.WriteLine("see the top of Program.cs"); return 2;
    }
}
finally { Directory.Delete(work, recursive: true); }
