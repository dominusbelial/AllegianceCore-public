using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.ClientCore.MonoGame.Vr;
using Microsoft.Xna.Framework.Input;
using static Check;

/// <summary>The VR switch with a headset that is only a counter: a real one cannot be had here.</summary>
internal static class Vr
{
    private static int _looked;
    public static VrSoftware Found() { Interlocked.Increment(ref _looked); return new(true, "libopenxr_loader.so.1", "Proof runtime"); }

    private sealed class Headset : IVrFrameSink
    {
        public int Frames;
        public bool Gone;
        public bool Failed => Gone;
        public VrStereoFrame? BeginFrame() { Frames++; return null; }
        public void SubmitFrame(int width, int height, VrEyeImages eyes) { }
        public void Dispose() { }
    }

    private static bool Attached(Client client) => client.Get<object?>("_vrHost") is { } host && (bool)host.GetType().GetProperty("Attached")!.GetValue(host)!;

    private static StartRow Now(Client client)
    {
        for (int i = 0; i < 200 && client.Row("VR headset").Detail!.Contains("looking for"); i++) { client.Frames(1); Thread.Sleep(5); }
        return client.Row("VR headset");
    }

    public static void Row(Client client)
    {
        client.Model.Show(StartPage.First); client.Frames(5);
        int before = _looked;
        client.Model.Show(StartPage.Normal); client.Frames(30);
        Is(Now(client) is { On: false, Detail: var detail } && detail!.StartsWith("ready: Proof runtime"), "off, and what was found is said: " + client.Row("VR headset").Detail);
        Is(_looked == before + 1, $"it looks once each time the page is opened, {_looked - before}");
        Is(client.Content.Groups.SelectMany(g => g.Rows).All(r => r.Label is not ("Edge darkening" or "Snap turn")), "no comfort rows without VR");
        client.Choose("Switch:VR headset"); client.Press(Keys.Enter);
        Is(Saved.VrHeadset && client.Row("VR headset").On == true && ((string)client.Call("StartSummary")!).Contains("VR headset"), "on is saved and said on the first page");
        client.Choose("Stepper:Edge darkening"); client.Press(Keys.Right);
        client.Choose("Switch:Snap turn"); client.Press(Keys.Enter);
        Is(Saved is { VrVignette: not VrVignetteLevel.Off, VrSnapTurn: true }, "the comfort rows are saved");
        Is(!Attached(client), "the launcher stays on the monitor");
    }

    public static void Off(Client client, string why)
    {
        Is(!Saved.VrHeadset, why + " switches VR off");
        client.Model.Show(StartPage.Normal); client.Frames(2);
        Is(client.Row("VR headset").On == false, why + ": the row says so");
    }

    /// <summary>On again, and Play: only now the headset gets pictures; when it fails, the game goes on and the switch stays.</summary>
    public static void Play(Client client)
    {
        Headset? made = null;
        client.Game.VrSinkAgain = () => made = new Headset();
        client.Model.Show(StartPage.Normal); client.Frames(2);
        client.Choose("Switch:VR headset"); client.Press(Keys.Enter);
        client.Frames(30);
        Is(made is null && !Attached(client), "nothing of VR starts before Play");
        client.Model.Show(StartPage.First); client.Choose("Play:Play"); client.Press(Keys.Enter);
        if (client.Model.Question == StartQuestion.KeepWindow) { Is(made is null, "not while the window is asked about"); client.Press(Keys.Left); client.Press(Keys.Enter); }
        client.Frames(5);
        Is(client.View == "Main" && made is { Frames: > 0 } && Attached(client), "Play attaches the headset");
        made!.Gone = true;
        client.Frames(5);
        Is(!Attached(client) && client.View == "Main" && client.Get<string?>("_vrNotice") is { Length: > 0 }, "a headset that is not there: the game goes on flat and says so");
        Is(Saved.VrHeadset, "the switch stays on");
    }

    public static void SafeSettings(Client client)
    {
        client.Model.Show(StartPage.Normal); client.Frames(2);
        Is(client.Row("VR headset").On == true, "VR is still on at the next start");
        client.Choose("Button:Use safe settings"); client.Press(Keys.Enter); client.Frames(3);
        Off(client, "Use safe settings");
    }

    /// <summary>--vr together with --start-window.</summary>
    public static void Asked(Client client)
    {
        client.Model.Show(StartPage.Normal);
        var row = Now(client);
        Is(row.Value == "on (this start)" && row.Detail!.Contains("--vr or ALLEGIANCE_VR"), "the row says why VR is on: " + row.Value + ", " + row.Detail);
        row.Change(0); client.Frames(2);
        Is(!Saved.VrHeadset && client.Row("VR headset").Value == "on (this start)", "the switch of this start is neither changed nor saved");
        Headset? made = null;
        client.Game.VrSinkAgain = () => made = new Headset();
        client.Model.Show(StartPage.First); client.Choose("Play:Play"); client.Press(Keys.Enter);
        if (client.Model.Question == StartQuestion.KeepWindow) { client.Press(Keys.Left); client.Press(Keys.Enter); }
        client.Frames(5);
        Is(made is not null && Attached(client) && !Saved.VrHeadset, "--vr starts the headset at Play");
    }

    public static void NotHere(Client client)
    {
        client.Set("_vrLook", null);
        client.Model.Show(StartPage.Normal); client.Frames(2);
        Is(client.Content.Groups.SelectMany(g => g.Rows).All(r => r.Label != "VR headset"), "no row where the game has no VR");
    }
}
