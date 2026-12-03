using Silk.NET.Core;
using Silk.NET.OpenXR;

namespace Allegiance.ClientCore.Vr;

/// <summary>The Android app the Khronos OpenXR loader has to be told about before
/// it can reach the headset's runtime: the JavaVM and the Activity, as JNI
/// pointers. The Android head fills it from .NET Android's runtime; it is null on
/// every other platform.</summary>
public sealed record OpenXrAndroidApp(nint JavaVm, nint Activity);

/// <summary><c>XR_KHR_loader_init_android</c>: <c>xrInitializeLoaderKHR</c> with
/// an <c>XrLoaderInitInfoAndroidKHR</c> chain, called before the first other
/// OpenXR call. The Android loader resolves the runtime through the system
/// runtime broker, which needs the app's VM and context.
/// <para>
/// <b>How the entry point is obtained.</b> <c>xrInitializeLoaderKHR</c> is an
/// extension command of the loader, not a core export of
/// <c>libopenxr_loader.so</c>: the pinned Khronos 1.1.65 Android loader exports
/// only the core entry points (<c>nm -D</c>: <c>xrCreateInstance</c>,
/// <c>xrGetInstanceProcAddr</c>, …), so a direct symbol lookup returns nothing.
/// OpenXR 1.1 spec, §"Instance" / <c>xrGetInstanceProcAddr</c>: "Various
/// functions are provided by API layers and extensions … Function pointers
/// obtained using <c>xrGetInstanceProcAddr</c> with <c>XR_NULL_HANDLE</c> as
/// <c>instance</c> are only valid for the loader and its API layers, and must be
/// used only before an instance is created." <c>XR_KHR_loader_init</c> §"New
/// Command" says the command "must be called before any other OpenXR command",
/// and the same section's <c>xrGetInstanceProcAddr</c> rule is what makes it
/// reachable: it is fetched with <c>XR_NULL_HANDLE</c> and called through the
/// returned pointer.
/// </para>
/// <para>
/// Silk.NET 2.23 exposes the struct (<see cref="LoaderInitInfoAndroidKHR"/>),
/// the core <c>xrGetInstanceProcAddr</c> (<see cref="XR.GetInstanceProcAddr"/>
/// with an <see cref="Instance"/> whose handle is 0) and the generic
/// <see cref="Silk.NET.OpenXR.Extensions.KHR.KhrLoaderInit"/> wrapper; the
/// wrapper resolves the command from the library handle directly
/// (<c>KhrLoaderInit(INativeContext)</c>), which is exactly the lookup the
/// Android loader refuses, so it is not used. The pointer returned by
/// <c>xrGetInstanceProcAddr</c> is called with the Android chain instead.</para>
/// </summary>
internal static unsafe class AndroidLoaderInit
{
    /// <summary>The extension command's name, as the loader's dispatch table
    /// spells it (<c>XR_KHR_LOADER_INIT_EXTENSION_NAME</c> +
    /// <c>"xrInitializeLoaderKHR"</c>).</summary>
    internal const string InitializeLoaderName = "xrInitializeLoaderKHR";

    /// <summary>Fetch <c>xrInitializeLoaderKHR</c> through
    /// <c>xrGetInstanceProcAddr</c> with <c>XR_NULL_HANDLE</c> (no instance
    /// exists yet) and call it with the app's JavaVM and Activity. A loader that
    /// does not offer the command, or a runtime that refuses the app, raises
    /// <see cref="VrUnavailableException"/>, which the presenter turns into the
    /// flat fallback.</summary>
    public static void Initialize(XR xr, OpenXrAndroidApp app, Action<string> log)
    {
        var info = new LoaderInitInfoAndroidKHR
        {
            Type = StructureType.LoaderInitInfoAndroidKhr,
            ApplicationVM = (void*)app.JavaVm,
            ApplicationContext = (void*)app.Activity,
        };

        PfnVoidFunction entry = default;
        // XR_NULL_HANDLE (Instance.Handle == 0): the loader's own dispatch table,
        // which is the only place the loader-init command exists.
        Result lookup = xr.GetInstanceProcAddr(default(Instance), InitializeLoaderName, &entry);
        if (lookup < 0)
            throw new VrUnavailableException($"xrGetInstanceProcAddr(XR_NULL_HANDLE, \"{InitializeLoaderName}\") failed: {lookup}");
        if (entry.Handle == null)
            throw new VrUnavailableException($"the OpenXR loader does not provide {InitializeLoaderName}");

        var initializeLoader = (delegate* unmanaged<LoaderInitInfoBaseHeaderKHR*, Result>)entry.Handle;
        Result result = initializeLoader((LoaderInitInfoBaseHeaderKHR*)&info);
        if (result < 0) throw new VrUnavailableException($"xrInitializeLoaderKHR failed: {result}");
        log("[vr] Android OpenXR loader initialised with the JavaVM and the Activity (XR_KHR_loader_init_android)");
    }

    /// <summary>The chain that <c>xrCreateInstance</c> carries on Android
    /// (<c>XR_KHR_android_create_instance</c>): the same pair again, which the
    /// runtime keeps for the life of the instance.</summary>
    public static InstanceCreateInfoAndroidKHR InstanceCreateInfo(OpenXrAndroidApp app) => new()
    {
        Type = StructureType.InstanceCreateInfoAndroidKhr,
        ApplicationVM = (void*)app.JavaVm,
        ApplicationActivity = (void*)app.Activity,
    };
}
