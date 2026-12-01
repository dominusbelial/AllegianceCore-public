using Android.App;
using Allegiance.ClientCore.MonoGame;

namespace Allegiance.ClientCore.Android;

/// <summary>
/// P1117 — the boot both of the head's activities share. The panel activity
/// (P1113) and the immersive activity (P1117) run the SAME game with the same
/// launch options: the connect profile seeded from <c>connect.json</c> on first
/// run, the embedded server's artwork extracted from the APK into private
/// storage (P1116), and the skirmish setup screen as the landing view. Only the
/// attachment of the VR frame sink differs, and that is the immersive activity's
/// own step.
/// </summary>
internal static class AndroidGameBoot
{
    public static Game1 Create(Activity activity)
    {
        var seed = AndroidConnectConfig.Load(activity.Assets!);
        var store = new AndroidConnectStore(activity);
        var profile = store.Load();

        if (!profile.Initialized && !string.IsNullOrWhiteSpace(seed.Host))
        {
            profile.Servers.Add(new SavedServer(seed.Host, seed.Host, unchecked((ushort)seed.Port)));
            if (!string.IsNullOrWhiteSpace(seed.PlayerName))
                profile.PlayerName = seed.PlayerName;
            if (!string.IsNullOrWhiteSpace(seed.LobbyUrl))
                profile.LobbyUrl = seed.LobbyUrl;
            profile.Initialized = true;
            store.Save(profile);
            Console.WriteLine($"[android] first-run: seeded connect profile from connect.json ({seed.Host}:{seed.Port}, '{profile.PlayerName}')");
        }

        Console.WriteLine($"[android] connect screen: {profile.Servers.Count} saved server(s), player '{profile.PlayerName}', lobby '{(profile.LobbyUrl.Length == 0 ? "(none)" : profile.LobbyUrl)}'");

        // P1116 (item 2) — the embedded server opens its artwork from a filesystem
        // path, so the server set packed in the APK (server/) is extracted into the
        // app's private files dir on first launch (versioned: an updated APK
        // re-extracts). That directory is the host's ArtPath.
        string? serverArtwork = ServerArtworkExtractor.Ensure(activity.Assets!, activity.FilesDir!.AbsolutePath);

        return new Game1(new Game1.LaunchOptions
        {
            PlayerName = profile.PlayerName,
            // No DirectHost: boot into the server-browser / connect screen.
            ConnectStore = store,
            TextPrompt = null,                       // Game1 defaults to MonoGame's KeyboardInput (soft keyboard)
            LobbyUrl = profile.LobbyUrl,             // empty = no lobby (manual connect only; 221 runs no lobby)
            AssetSource = new AndroidAssetSource(activity.Assets!),
            // P1116 (Quest Q4) — the panel runs the whole skirmish in this process:
            // offline profile (in-process bots, 2v2..4v4), the extracted server
            // artwork root, and the skirmish setup screen as its landing view. The
            // intro's LAN rows are hidden by the offline profile
            // (IntroScreenModel.Entries); "Play Online" still opens the P500
            // connect screen.
            Intro = true,
            OfflinePanel = true,
            ServerArtworkPath = serverArtwork,
        });
    }
}
