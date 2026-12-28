using Allegiance.ClientCore.MonoGame;
using MonoGame.Runtime.Browser.WebGL2;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("browser")]

// The host page has already copied the content into the page's file system, where File.* finds it.
Environment.SetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH", "/Content/Artwork");
try { await BrowserGame.RunAsync(new Game1(new Game1.LaunchOptions { Intro = true, PlayerName = "pilot" })); }
catch (Exception e) { Console.Error.WriteLine(e); throw; }   // the host page shows only the message
