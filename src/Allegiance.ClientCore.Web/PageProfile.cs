#if AOT_PROFILE
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;

namespace Allegiance.ClientCore.Web;

/// <summary>Only in the recording build (<c>WasmProfilers=aot</c>): the runtime writes the list of methods used so far when
/// <see cref="FinishMethodProfile"/> is entered. The published page compiles the methods on that list and interprets the rest.</summary>
internal static partial class PageProfile
{
    private static byte[] _recorded = [];

    /// <summary>The runtime finds this method by its bare name, so no other may have it.</summary>
    [JSExport]
    internal static void FinishMethodProfile() => Console.WriteLine("[profile] recorded");

    [JSExport]
    internal static byte[] Recorded() => _recorded;

    /// <summary>Called by the runtime with the list.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0060", Justification = "The runtime passes three arguments.")]
    internal static void KeepMethodProfile(ref byte data, int length, string extra) =>
        _recorded = MemoryMarshal.CreateReadOnlySpan(ref data, length).ToArray();
}
#endif
