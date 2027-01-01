using Allegiance.ClientCore.MonoGame.Platform;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// P731 — the desktop player preferences file, <c>player.json</c>. Lives OUTSIDE
/// the install (portable-bundle friendly) at
/// <c>%AppData%/AllegianceCore/player.json</c>. Remembers the last server, the
/// pilot name, the lobby URL, and a recent-server list so the intro screen
/// starts with the player's last values (native remembered the last character
/// name — <c>trekClient.SaveCharacterName</c>, introscreen.cpp:1607 — and this
/// port extends that to the server and a recent list per the task brief).
/// <para>
/// Field names deliberately match the P726 player-bundle shape
/// (<c>server</c>/<c>port</c>/<c>pilot</c>/<c>lobby</c>) so a bundled client and
/// this intro screen read the same file; <c>recent</c> is this port's addition.
/// Parsing is tolerant on load (corrupt/missing → defaults, never a crash).</para>
/// </summary>
public sealed class IntroPreferences
{
    public string Server { get; set; } = "";
    public int Port { get; set; } = 6073;
    public string Pilot { get; set; } = "pilot";
    public string Lobby { get; set; } = "http://127.0.0.1:5000";
    // Share the nested collector setting with PlayerConfig; ordinary preference saves must retain it.
    public BenchmarkCollectorConfig? Benchmark { get; set; }
    /// <summary>Recent server identities (<c>host</c> or <c>host:port</c>), newest
    /// first, capped to a small size.</summary>
    public List<string> Recent { get; set; } = new();

    /// <summary>SP-6 — remembered local skirmish choices (offline), restored when the
    /// Skirmish setup screen opens. Absent <c>null</c> leaves the defaults.</summary>
#if !SMALLGAME
    public Allegiance.SinglePlayer.SkirmishPrefs? Skirmish { get; set; }

    /// <summary>SS2 — the size on the main menu's Quick Skirmish row, apart from the skirmish screen's. Absent: the
    /// skirmish default.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Allegiance.SinglePlayer.SkirmishSize? QuickSkirmishSize { get; set; }

    /// <summary>MA-037 — the best result of every challenge that was played, under the challenge's key. Kept here only.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, Allegiance.SinglePlayer.Challenges.ChallengeResult>? Challenges { get; set; }
#endif

    /// <summary>TR-2 — the native <c>Ui.ShowStartupTrainingSuggestion</c> config flag
    /// (WinTrek/introscreen.cpp:1305, 1055): the first-run dialog suggesting the player
    /// train before going online is shown once, until they launch a mission or tick
    /// "don't ask me again", which clears the flag. Default <c>true</c> on a fresh
    /// install (native's <c>false == HasTrained</c>).</summary>
    public bool ShowStartupTrainingSuggestion { get; set; } = true;

    /// <summary>MA-008 — the player has flown a training lesson to its end. Until then the training list
    /// opens on First Flight. Older profiles have no record, so they count as not finished.</summary>
    public bool FinishedTraining { get; set; }

    /// <summary>P789 — the user's game-over performance-panel toggle (the O key).
    /// Null = never toggled → the default applies: shown for Showcase matches,
    /// hidden for multiplayer/normal skirmish.</summary>
    public bool? PerfPanelShown { get; set; }

    /// <summary>P757 — the in-flight chat pane's default channel filter (native
    /// Game Options "Chat/Mute/Filter" family, WinTrek.cpp:4568-4582): true =
    /// start the pane in the native player-chats-only mode (m_bPlayerChatsOnly,
    /// chatpane.cpp:146), false = show every line (the port's historical
    /// default, since its chat log is also the console surface).</summary>
    public bool ChatFilterPlayersOnly { get; set; }

    /// <summary>P806 — native <c>FilterChatsToAll</c> (WinTrek.cpp:3271-3272,
    /// default <b>true</b>: a fresh install filters them). Native applies it in
    /// <c>ReceiveChat</c> — a message to <c>CHAT_EVERYONE</c> while in game is
    /// dropped (<c>trekigc.cpp:4493</c>) — and exposes the toggle on the Game
    /// Options → Chat/Mute/Filter submenu (<c>idmFilterChatsToAll</c>,
    /// WinTrek.cpp:4572/4706-4722).</summary>
    public bool FilterChatsToAll { get; set; } = true;

    /// <summary>P871 / SIM-0179 — native <c>m_bEnableFeedback</c>, loaded from
    /// <c>EnableFeedback</c> with a default of <b>1</b> (on):
    /// <c>m_bEnableFeedback = (LoadPreference("EnableFeedback", 1) != 0)</c>
    /// (<c>WinTrek/WinTrek.cpp:3049</c>), toggled by the Options → Game menu's
    /// <c>idmToggleEnableFeedback</c> (<c>:5308-5313,4599</c>) and gating every
    /// device call (<c>:8162-8166</c>).</summary>
    public bool EnableForceFeedback { get; set; } = true;

    /// <summary>P893 — the positional-3D sound switch (Sound Options →
    /// "Positional 3D Sound"). <b>Default true = native behaviour</b>: native
    /// plays every world sound through DirectSound3D and never shipped a 3D
    /// on/off toggle (its only sound options are quality + hardware acceleration,
    /// WinTrek.cpp:3022-3024) — the switch is a port addition so the native
    /// 3D mix can be A/B'd by ear against the pre-P893 curve mix.</summary>
    public bool Enable3DSound { get; set; } = true;

    /// <summary>MA-016 — show the text of voice lines while they play. A port
    /// addition, off by default.</summary>
    public bool VoiceCaptions { get; set; }

    /// <summary>Hear and read the voice lines of the bots. A port addition, on by default.</summary>
    public bool BotChatter { get; set; } = true;

    /// <summary>BM1 — while the player commands a skirmish, the game proposes bomb runs. A port addition, on by default.</summary>
    public bool BombRunProposals { get; set; } = true;

    /// <summary>The port's own sounds of the largest weapons and its backgrounds, instead of the original's.</summary>
    public bool NewEffects { get; set; } = true;

    /// <summary>SD1 — the volumes of the Sound Options, in percent. Absent on an older profile: 100 each, the level the
    /// game always had. A port addition; native has separate effect, voice and music volumes in its menu
    /// (<c>WinTrek/WinTrek.cpp:4554-4560</c>).</summary>
    public Audio.SoundVolumes Volumes { get; set; } = Audio.SoundVolumes.Default;

    /// <summary>SD1 — the sound mix for large battles instead of the classic one. A port addition; on by default since the owner
    /// compared both by ear (2026-12-24).</summary>
    public bool NewSoundMix { get; set; } = true;

    /// <summary>GM1 — the music switch and its level. Without music files there is nothing to hear.</summary>
    public bool Music { get; set; } = true;
    public float MusicLevel { get; set; } = 0.55f;

    /// <summary>GM3 — the music plays in online matches, too. Needs <see cref="Music"/>. Off by default.</summary>
    public bool OnlineMusic { get; set; }

    /// <summary>LA1 — VR: play in the headset. The start window's switch; <c>--vr</c> does the same for one start without this.
    /// A port addition, off by default.</summary>
    public bool VrHeadset { get; set; }

    /// <summary>MA-031 — VR: darken the edges of the view while the ship turns or
    /// accelerates hard, and how much. A port addition, off by default.</summary>
    public Vr.VrVignetteLevel VrVignette { get; set; }

    /// <summary>MA-031 — VR: keys, joystick and thumbstick clicks turn the view in the
    /// cockpit in steps. A port addition, off by default.</summary>
    public bool VrSnapTurn { get; set; }

    /// <summary>P948 — native's Game Options → "Y Axis Not Flipped"
    /// (<c>m_bFlipY</c>, loaded from <c>LoadPreference("FlipY", 0)</c> at
    /// <c>WinTrek.cpp:3048</c>, toggled+SAVED by <c>ToggleFlipY</c> at
    /// <c>:5297-5305</c>, applied to the pitch axis at <c>:10849-10851</c>).
    /// Default <c>false</c> = native's default 0 (not inverted). Inverts the
    /// mouse-flight pitch axis (<c>MouseFlightController.InvertPitch</c>).</summary>
    public bool InvertMouseY { get; set; }

    /// <summary>P948 — native's <c>MouseSensitivity</c> preference
    /// (<c>LoadPreference("MouseSensitivity", "0.6")</c>, <c>WinTrek.cpp:2809</c>;
    /// ±0.01 within [0.1, 2.0] and SAVED by <c>AdjustMouseSens</c>,
    /// <c>:5512-5531</c>). Missing on a legacy profile → native's 0.6, which is
    /// also what restores native's effective mouse scale (see
    /// <c>MouseFlightController.DefaultMouseSensitivity</c>).</summary>
    public float MouseSensitivity { get; set; } = Flight.MouseFlightController.DefaultMouseSensitivity;

    /// <summary>Native midQuality default (ds3dengine.cpp:333), persisted by the
    /// shared Sound Options menu. OpenAL presets control voice count.</summary>
    public Audio.AudioQuality AudioQuality { get; set; } = Audio.AudioQuality.Medium;

    /// <summary>P761 — the pilot's profile description, edited on the character
    /// sheet (native CharInfoScreen OnButtonApply sends
    /// CHARACTER_INFO_EDIT_DESCRIPTION to the club server; this port has no
    /// club channel, so the applied text is stored LOCALLY here — the parity
    /// row stays partial for exactly that reason).</summary>
    public string PilotDescription { get; set; } = "";

    /// <summary>P979 — the <c>visuals</c> group: this profile's visual-enhancement
    /// flags (flat <c>{ "radialVisibility": true, "viewRange": 12000 }</c>, see
    /// <see cref="Rendering.VisualOptions"/>). Missing on a legacy profile and
    /// unknown keys ignored — then the defaults of the flag table hold.
    /// The in-flight render reads the EFFECTIVE options (this group plus the
    /// client-only <c>--visuals</c> launch override), which is why the group is
    /// stored rather than the resolved object.</summary>
    [JsonPropertyName("visuals")]
    public Rendering.VisualOptions? Visuals { get; set; }

    /// <summary>MA-020 — <c>"remodelled"</c> when the player switched ships to the remodelled look. Absent, or any
    /// other value, is the classic look, and classic is not written: a profile that never switched stays as it is.
    /// Kept while no remodel pack is installed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShipLook { get; set; }

    [JsonIgnore]
    public bool Remodelled
    {
        get => string.Equals(ShipLook, "remodelled", StringComparison.OrdinalIgnoreCase);
        set => ShipLook = value ? "remodelled" : null;
    }

    /// <summary>WL1 — the original's explosions, smoke and light (<see cref="Rendering.LookState.ClassicEffects"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ClassicEffects { get; set; }

    /// <summary>WL1 — how the side stood that the look key left, and the player's own mix. Absent until there is one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Rendering.LookState? OtherLook { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Rendering.LookState? OwnLook { get; set; }

    /// <summary>The ships that came with the game (complete edition) have been shown once: from then on the player's own choice counts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BundledShipsShown { get; set; }

    /// <summary>RP1 — the player does not want the main menu to offer the remodelled ships. The options still have them.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RemodelOfferDismissed { get; set; }

#if !SMALLGAME
    /// <summary>LA1 — the window the player chose in the start window. Absent: borderless on the monitor the start window is on.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StartWindow.WindowChoice? Window { get; set; }
    /// <summary>LA1 — the graphics settings the player had made before choosing a preset, offered again beside the presets.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Rendering.QualityState? OwnQuality { get; set; }
    /// <summary>HO1 — the last choices for a game others can join. Never its password.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Allegiance.SinglePlayer.HostPrefs? Host { get; set; }
#endif
    /// <summary>LA1 — the start window's colours, <c>Light</c> or <c>Dark</c>. Absent, or anything else: as the desktop has it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LauncherTheme { get; set; }
    /// <summary>LA1 — "do not show again" in the start window.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SkipStartWindow { get; set; }

    /// <summary>MA-047 — the look packs that are on, by folder name, in the order they were turned on: the last one wins.
    /// Absent when there are none. A pack that is away for now stays listed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? LookPacks { get; set; }

    /// <summary>MA-039 — record every match this player joins into the <c>recordings</c> folder beside this
    /// file. Off by default; native has no recorder.</summary>
    public bool RecordMatches { get; set; }

    /// <summary>MA-039 — the sizes the option steps through, and the most the folder may hold in MB.</summary>
    public static readonly int[] RecordingLimits = [100, 250, 500, 1000, 2000, 5000];
    public int RecordingLimitMb { get; set; } = 500;

    public const int MaxRecent = 8;

    public static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AllegianceCore");
    /// <summary>P948 — <c>player.json</c>, overridable with
    /// <c>ALLEGIANCE_PLAYER_SETTINGS</c> for an isolated run/test (the same
    /// convention as <c>ALLEGIANCE_HUD_SETTINGS</c>/<c>ALLEGIANCE_GRAPHICS_SETTINGS</c>).</summary>
    public static string FilePath => Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS")
        ?? Path.Combine(DirectoryPath, "player.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
#if BROWSER
        TypeInfoResolver = BrowserProfileJson.Default,
#endif
    };

    public static IntroPreferences Load(string? path = null) => Load(path, ProfileStorage.Default);

    public static IntroPreferences Load(string? path, IProfileStorage? storage)
    {
        storage ??= ProfileStorage.Default;
        path ??= FilePath;
        try
        {
            if (!storage.Exists(path)) return new IntroPreferences();
            var json = storage.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return new IntroPreferences();
            var prefs = JsonSerializer.Deserialize<IntroPreferences>(json, JsonOptions) ?? new IntroPreferences();
            prefs.Normalize();
#if !SMALLGAME
            // EG1 — once: the saved profile then has the new switches.
            if ((prefs.Visuals?.MovedTo ?? prefs.OtherLook?.Visuals?.MovedTo) is { } look)
            {
                Console.WriteLine($"[look] the profile had the look \"{Rendering.WholeLooks.Name(look)}\" of an older version; it now has that look as it is today");
                prefs.Save(path, storage);
            }
#endif
            return prefs;
        }
        catch (Exception)
        {
            // Corrupt file degrades to defaults; never crash the intro screen.
            return new IntroPreferences();
        }
    }

    /// <summary>P948 — keep the persisted mouse sensitivity inside native's
    /// [0.1, 2.0] range and replace a non-finite value with the default, so a
    /// hand-edited or corrupt <c>player.json</c> can never wedge the flight axes.</summary>
    public void Normalize()
    {
        float fallback = Flight.MouseFlightController.DefaultMouseSensitivity;
        MouseSensitivity = float.IsFinite(MouseSensitivity)
            ? Math.Clamp(MouseSensitivity, Flight.MouseFlightController.MinMouseSensitivity,
                Flight.MouseFlightController.MaxMouseSensitivity)
            : fallback;
        if (!Enum.IsDefined(VrVignette)) VrVignette = Vr.VrVignetteLevel.Off;
        Volumes = Volumes.Normalized();
        if (RecordingLimitMb is < 10 or > 100_000) RecordingLimitMb = 500;
        // P979 — keep a hand-edited visuals range inside the flag table's bounds
        // (the toggle has no invalid state: a missing key already reads OFF).
        if (Visuals is not null)
        {
            foreach (var definition in Rendering.VisualFlags.Definitions)
            {
                if (definition.Kind != Rendering.VisualFlagKind.Range) continue;
                Visuals.SetValue(definition.Key, Visuals.Value(definition.Key));
            }
        }
    }

    public void Save(string? path = null) => Save(path, ProfileStorage.Default);

    public void Save(string? path, IProfileStorage? storage)
    {
        storage ??= ProfileStorage.Default;
        path ??= FilePath;
        try
        {
            Normalize();
            storage.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            storage.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception)
        {
            // Preferences are best-effort; a read-only home must not crash boot.
        }
    }

    /// <summary>MA-020 — the first save of a session costs tens of milliseconds, because the JSON writer is built then.
    /// This builds it, without touching the file, so that a save during flight does not cost a frame.</summary>
    internal void PrepareSaving() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Record a just-joined server in <see cref="Recent"/> (newest first,
    /// de-duplicated, capped), and remember it as the last <see cref="Server"/>/<see cref="Port"/>.</summary>
    public void Remember(string host, int port)
    {
        string id = $"{host}:{port}";
        Server = host;
        Port = port;
        Recent.RemoveAll(r => r == id);
        Recent.Insert(0, id);
        if (Recent.Count > MaxRecent)
            Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
    }
}
