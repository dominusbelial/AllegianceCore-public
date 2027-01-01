using System.Runtime.InteropServices.JavaScript;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.Web;
using Allegiance.Core.Wire;
using MonoGame.Runtime.Browser.WebGL2;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("browser")]

try
{
    // The game's files are in the page's file system, where File.* finds them.
    Environment.SetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH", "/Content/Artwork");
    // The canvas has the screen's own pixels, so the HUD needs the page's zoom like the desktop's scale.
    Environment.SetEnvironmentVariable(Allegiance.ClientCore.MonoGame.Rendering.DisplayDensity.EnvOverride,
        JSHost.GlobalThis.GetPropertyAsDouble("devicePixelRatio").ToString(System.Globalization.CultureInfo.InvariantCulture));
    BrotliInput.Decoder = BrotliDecoder.Unpack;
    using var location = JSHost.GlobalThis.GetPropertyAsJSObject("location")!;
    string origin = location.GetPropertyAsString("origin")!;
    ServerListing.LoopbackDirectory = new Uri(origin).IsLoopback;
    string folder = location.GetPropertyAsString("pathname")!;
    await PageContent.OpenAsync(folder[..(folder.LastIndexOf('/') + 1)]);
    Environment.SetEnvironmentVariable("HOME", "/Profile");   // every settings file of the game is below it
    PageContent.OpenProfile("/Profile");
    // .NET names these folders only when they exist; without them the settings land outside the profile.
    Directory.CreateDirectory("/Profile/.local/share");
    Directory.CreateDirectory("/Profile/.config");
    await PageContent.Stage("menu");
    ContentFiles.Stage = PageContent.Stage;
    ContentFiles.Here = PageContent.Here;
    ContentFiles.LetGo = PageContent.LetGo;
    ContentFiles.ShowNewLook = PageContent.ShowNewLook;
    Allegiance.ClientCore.MonoGame.Rendering.HdCompressedUpload.UseOnPage();
    Allegiance.ClientCore.MonoGame.Audio.GameScore.DecodeMusic = PageContent.DecodeMusic;
    await PageSound.OpenAsync(folder[..(folder.LastIndexOf('/') + 1)]);
    var entry = Allegiance.ClientCore.Browser.Pages.BrowserEntry.Parse(location.GetPropertyAsString("search"));
    var game = new Game1(new Game1.LaunchOptions
    {
        Intro = true, PlayerName = "pilot", LobbyUrl = origin, LobbyUrlExplicit = true,   // the page's own lobby, and no other
        OriginalLook = (location.GetPropertyAsString("search") ?? "").Contains("look=original"),
        BestLook = (location.GetPropertyAsString("search") ?? "") is var asked && (asked.Contains("look=best") || entry.Watch && !asked.Contains("look=")),   // who only watches sees the best
        QuickPlay = entry.Play, WatchBattle = entry.Watch, QuickPlayServer = JSHost.GlobalThis.GetPropertyAsString("allegianceServer"),
        QuickPlayRoute = JSHost.GlobalThis.GetPropertyAsString("allegianceRoute"),
    })
    {
        // The page asks for pictures at the screen's own rate: one update for each, as in VR. With a fixed step a
        // slow picture is followed by several updates, which make the next one slower still.
        IsFixedTimeStep = false,
    };
    PageKeys.InBattle = () => game.InBattle;
    PageKeys.WatchBattle = game.ToggleWatchBattle;
    PageKeys.Watching = () => game.WatchesBattle;
    PageKeys.LoadingLine = () => game.LoadingLine;
    await BrowserGame.RunAsync(game);
}
catch (Exception e) { Console.Error.WriteLine(e); throw; }   // the host page shows only the message
