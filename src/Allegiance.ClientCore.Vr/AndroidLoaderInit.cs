using Silk.NET.Core.Contexts;
using Silk.NET.OpenXR;
using Silk.NET.OpenXR.Extensions.KHR;

namespace Allegiance.ClientCore.Vr;

/// <summary>The Android app the Khronos OpenXR loader has to be told about before
/// it can reach the headset's runtime: the JavaVM and the Activity, as JNI
/// pointers. The Android head fills it from .NET Android's runtime; it is null on
/// every other platform.</summary>
public sealed record OpenXrAndroidApp(nint JavaVm, nint Activity);

/// <summary><c>XR_KHR_loader_init_android</c>: <c>xrInitializeLoaderKHR</c> with
/// an <c>XrLoaderInitInfoAndroidKHR</c> chain, called on the loader handle before
/// the first other OpenXR call. The Android loader resolves the runtime through
/// the system runtime broker, which needs the app's VM and context. Silk.NET
/// 2.23 exposes the struct (<see cref="LoaderInitInfoAndroidKHR"/>) and the
/// loader-init entry point (<see cref="KhrLoaderInit"/>) but has no Android
/// convenience wrapper, so the two JNI pointers are passed straight through.</summary>
internal static unsafe class AndroidLoaderInit
{
    public static void Initialize(INativeContext loader, OpenXrAndroidApp app, Action<string> log)
    {
        var info = new LoaderInitInfoAndroidKHR
        {
            Type = StructureType.LoaderInitInfoAndroidKhr,
            ApplicationVM = (void*)app.JavaVm,
            ApplicationContext = (void*)app.Activity,
        };
        Result result = new KhrLoaderInit(loader).InitializeLoader((LoaderInitInfoBaseHeaderKHR*)&info);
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
