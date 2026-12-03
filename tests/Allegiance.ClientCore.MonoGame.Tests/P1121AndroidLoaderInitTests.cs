using System.Runtime.InteropServices;
using Allegiance.ClientCore.Vr;
using Silk.NET.Core;
using Silk.NET.Core.Contexts;
using Silk.NET.OpenXR;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1121 — the Android loader-init call must be fetched from the loader's
/// dispatch table. <c>libopenxr_loader.so</c> (Khronos 1.1.65) exports only the
/// core entry points; <c>xrInitializeLoaderKHR</c> is an extension command
/// (XR_KHR_loader_init) that the spec reaches through
/// <c>xrGetInstanceProcAddr(XR_NULL_HANDLE, "xrInitializeLoaderKHR", …)</c>.
/// These tests stand a fake native loader behind Silk.NET's
/// <see cref="LamdaNativeContext"/>: it answers exactly one symbol,
/// <c>xrGetInstanceProcAddr</c>, records what the presenter asks for, and hands
/// back a fake <c>xrInitializeLoaderKHR</c>. Nothing touches a real loader,
/// device or android runtime, so this runs in the fast tier.
/// </summary>
public unsafe class P1121AndroidLoaderInitTests
{
    private const string GetProcAddrName = "xrGetInstanceProcAddr";

    // Addresses of the two fake entry points the fake loader serves.
    private static readonly nint GetProcAddrAddress =
        (nint)(delegate* unmanaged<Instance, byte*, PfnVoidFunction*, Result>)&FakeGetInstanceProcAddr;
    // The fake command is a managed delegate: its function pointer is what the
    // fake loader hands back, and the production code calls it as an unmanaged
    // XRAPI function. Kept in a static field so the GC never collects it.
    private delegate int InitLoaderFn(nint info);

    private static readonly PfnVoidFunction InitializeLoaderEntry =
        new InitLoaderFn(FakeInitializeLoader);

    // What the fake loader/command saw in the current test.
    private static readonly List<string> SymbolLookups = new();
    private static readonly List<string> ProcAddrNames = new();
    private static readonly List<ulong> ProcAddrInstances = new();
    private static readonly List<LoaderInitInfoAndroidKHR> InitInfos = new();
    private static Result s_getProcAddrResult = Result.Success;
    private static Result s_initializeLoaderResult = Result.Success;
    private static bool s_returnNullEntry;

    private static void Reset()
    {
        SymbolLookups.Clear();
        ProcAddrNames.Clear();
        ProcAddrInstances.Clear();
        InitInfos.Clear();
        s_getProcAddrResult = Result.Success;
        s_initializeLoaderResult = Result.Success;
        s_returnNullEntry = false;
    }

    /// <summary>The fake loader's only export: <c>xrGetInstanceProcAddr</c>.
    /// Every other name a caller asks the library handle for gets 0, exactly as
    /// a real loader that does not export the loader-init command.</summary>
    private static INativeContext FakeLoader()
    {
        return new LamdaNativeContext(name =>
        {
            SymbolLookups.Add(name);
            return name == GetProcAddrName ? GetProcAddrAddress : 0;
        });
    }

    [UnmanagedCallersOnly]
    private static Result FakeGetInstanceProcAddr(Instance instance, byte* name, PfnVoidFunction* function)
    {
        ProcAddrInstances.Add(instance.Handle);
        ProcAddrNames.Add(Marshal.PtrToStringUTF8((nint)name) ?? "");
        if (s_returnNullEntry) *function = default;
        else *function = InitializeLoaderEntry;
        return s_getProcAddrResult;
    }

    private static int FakeInitializeLoader(nint info)
    {
        InitInfos.Add(*(LoaderInitInfoAndroidKHR*)info);
        return (int)s_initializeLoaderResult;
    }

    private static (XR Xr, List<string> Log) PresenterApi()
    {
        var log = new List<string>();
        return (new XR(FakeLoader()), log);
    }

    [Fact]
    public void The_loader_init_command_is_fetched_through_get_instance_proc_addr_with_a_null_instance()
    {
        Reset();
        var (xr, log) = PresenterApi();
        var app = new OpenXrAndroidApp(0x11223344, 0x55667788);

        AndroidLoaderInit.Initialize(xr, app, log.Add);

        // 1. The command came from xrGetInstanceProcAddr with XR_NULL_HANDLE,
        //    not from a direct export lookup: the loader handle was asked for
        //    xrGetInstanceProcAddr and nothing else (a real 1.1.65 loader exports
        //    no xrInitializeLoaderKHR at all, so a direct lookup would fail).
        Assert.Equal(new[] { GetProcAddrName }, SymbolLookups);
        Assert.DoesNotContain(AndroidLoaderInit.InitializeLoaderName, SymbolLookups);

        // 2. That call carried the null instance handle and the extension name.
        Assert.Equal(new[] { AndroidLoaderInit.InitializeLoaderName }, ProcAddrNames);
        Assert.Equal(new ulong[] { 0 }, ProcAddrInstances);

        // 3. The returned pointer was called once with the same
        //    XrLoaderInitInfoAndroidKHR chain: the struct type and the two JNI
        //    pointers the Android head captured.
        var info = Assert.Single(InitInfos);
        Assert.Equal(StructureType.LoaderInitInfoAndroidKhr, info.Type);
        Assert.Equal((nint)app.JavaVm, (nint)info.ApplicationVM);
        Assert.Equal((nint)app.Activity, (nint)info.ApplicationContext);

        Assert.Contains(log, line => line.Contains("XR_KHR_loader_init_android", StringComparison.Ordinal));
    }

    [Fact]
    public void A_loader_without_the_command_falls_back_instead_of_crashing()
    {
        // xrGetInstanceProcAddr succeeds but hands back no pointer.
        Reset();
        s_returnNullEntry = true;
        var (xr, log) = PresenterApi();

        var error = Assert.Throws<VrUnavailableException>(() =>
            AndroidLoaderInit.Initialize(xr, new OpenXrAndroidApp(1, 2), log.Add));
        Assert.Contains(AndroidLoaderInit.InitializeLoaderName, error.Message);
        Assert.Empty(InitInfos);
    }

    [Fact]
    public void A_failing_dispatch_lookup_or_command_result_is_a_vr_unavailable_error()
    {
        Reset();
        s_getProcAddrResult = Result.ErrorExtensionNotPresent;
        var (xr, log) = PresenterApi();
        var lookup = Assert.Throws<VrUnavailableException>(() =>
            AndroidLoaderInit.Initialize(xr, new OpenXrAndroidApp(1, 2), log.Add));
        Assert.Contains(GetProcAddrName, lookup.Message);
        Assert.Empty(InitInfos);

        // The command itself refusing the app (no runtime reachable from the
        // broker) is the other failure the flat fallback has to survive.
        Reset();
        s_initializeLoaderResult = Result.ErrorRuntimeUnavailable;
        (xr, log) = PresenterApi();
        var call = Assert.Throws<VrUnavailableException>(() =>
            AndroidLoaderInit.Initialize(xr, new OpenXrAndroidApp(1, 2), log.Add));
        Assert.Contains(AndroidLoaderInit.InitializeLoaderName, call.Message);
        Assert.Single(InitInfos);
    }
}
