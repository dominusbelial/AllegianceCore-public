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
    Allegiance.ClientCore.MonoGame.Audio.GameScore.DecodeMusic = PageContent.DecodeMusic;
    await BrowserGame.RunAsync(new Game1(new Game1.LaunchOptions
    {
        Intro = true, PlayerName = "pilot", LobbyUrl = origin, LobbyUrlExplicit = true,   // the page's own lobby, and no other
    }));
}
catch (Exception e) { Console.Error.WriteLine(e); throw; }   // the host page shows only the message
