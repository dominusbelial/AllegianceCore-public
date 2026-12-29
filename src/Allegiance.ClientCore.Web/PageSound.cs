using System.Runtime.InteropServices.JavaScript;
using Allegiance.ClientCore.MonoGame.Audio;

namespace Allegiance.ClientCore.Web;

/// <summary>The mixer in the browser's audio thread (wwwroot/sound.js).</summary>
internal sealed partial class PageSound : IPageMixPort
{
    private PageSound(int rate) => Rate = rate;
    public int Rate { get; }
    public bool Running => IsRunning();

    /// <summary>Without it the game plays its older mix on the page's own thread.</summary>
    public static async Task OpenAsync(string pageFolder)
    {
        try
        {
            await JSHost.ImportAsync("sound", pageFolder + "sound.js");
            PageMixOutput.Port = new PageSound(await Open());
        }
        catch (JSException e) { Console.WriteLine($"[sound] no audio thread, the older mix plays: {e.Message}"); }
    }

    public void Wave(int id, byte[] samples, int rate, int channels) => SendWave(id, samples, rate, channels);
    public void Frame(Span<double> state) => SendFrame(state);

    [JSImport("open", "sound")]
    private static partial Task<int> Open();
    [JSImport("running", "sound")]
    private static partial bool IsRunning();
    [JSImport("wave", "sound")]
    private static partial void SendWave(int id, [JSMarshalAs<JSType.MemoryView>] Span<byte> samples, int rate, int channels);
    [JSImport("frame", "sound")]
    private static partial void SendFrame([JSMarshalAs<JSType.MemoryView>] Span<double> state);
}
