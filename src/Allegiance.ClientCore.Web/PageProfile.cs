#if AOT_PROFILE
using System.Runtime.InteropServices.JavaScript;

namespace Allegiance.ClientCore.Web;

/// <summary>Only in the recording build (<c>WasmProfilers=aot</c>): the runtime writes the list of methods used so far when this one is entered.
/// The published page compiles the methods on that list and interprets the rest.</summary>
internal static partial class PageProfile
{
    [JSExport]
    internal static void Stop() => Console.WriteLine("[profile] recorded");
}
#endif
