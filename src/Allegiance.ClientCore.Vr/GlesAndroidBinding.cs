using System.Runtime.InteropServices;
using Silk.NET.OpenXR;
using Silk.NET.OpenXR.Extensions.KHR;
using XrSession = Silk.NET.OpenXR.Session;

namespace Allegiance.ClientCore.Vr;

/// <summary>Android (Meta Quest): MonoGame's own EGL display, config and context,
/// captured on the render thread with that context current. The session binds to
/// them with <c>XrGraphicsBindingOpenGLESAndroidKHR</c> under
/// <c>XR_KHR_opengl_es_enable</c>; the instance creation must additionally chain
/// <c>XrInstanceCreateInfoAndroidKHR</c> (<c>XR_KHR_android_create_instance</c>),
/// so that extension is required too. This is the fourth binding, after WGL,
/// GLX and EGL.</summary>
internal sealed unsafe class GlesAndroidBinding(
    nint display, nint config, nint context, nint drawSurface, nint readSurface, nint eglGetProc)
    : GlContextBinding
{
    /// <summary>Chains the app's JavaVM and Activity into the instance create.
    /// The extension defines no entry points, so it is only a name to enable.</summary>
    public const string AndroidCreateInstanceExtension = "XR_KHR_android_create_instance";

    private const string LibEgl = "libEGL.so";
    private const string LibGles = "libGLESv2.so";
    private const int EglConfigId = 0x3028;
    private const int EglNone = 0x3038;
    private const int EglDraw = 0x3059;
    private const int EglRead = 0x305A;

    public override string Name => "EGL/GLES (Android)";

    public override IReadOnlyList<string> Extensions => [OpenGlEsExtension, AndroidCreateInstanceExtension];

    public override string MissingExtensionReason(string extension) => extension == AndroidCreateInstanceExtension
        ? $"the OpenXR runtime does not offer {AndroidCreateInstanceExtension}; an Android session needs the app's JavaVM and Activity"
        : $"the OpenXR runtime does not offer {extension}; it has no OpenGL ES session support";

    public override StructureType SwapchainImageType => StructureType.SwapchainImageOpenglESKhr;

    public override bool UsesGlEs => true;

    /// <summary>MonoGame's EGL context on the render thread. The config is read
    /// back through <c>eglQueryContext</c> + <c>eglChooseConfig</c> exactly as the
    /// desktop EGL binding does, because the runtime wants the EGLConfig the
    /// context was created with.</summary>
    public static new GlesAndroidBinding Capture()
    {
        nint library;
        nint context;
        try
        {
            library = NativeLibrary.Load(LibEgl);
            context = GetCurrentContext();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new VrUnavailableException("libEGL.so is not loadable on this device");
        }
        if (context == 0) throw new VrUnavailableException("no OpenGL ES context is current on the render thread");
        nint display = GetCurrentDisplay();
        if (display == 0) throw new VrUnavailableException("the current EGL context has no display");

        int configId = 0, count = 0;
        if (QueryContext(display, context, EglConfigId, &configId) == 0)
            throw new VrUnavailableException("eglQueryContext could not read the context's config id");
        int* attributes = stackalloc int[] { EglConfigId, configId, EglNone };
        nint config;
        if (ChooseConfig(display, attributes, &config, 1, &count) == 0 || count < 1)
            throw new VrUnavailableException($"eglChooseConfig found no config with id {configId}");
        return new GlesAndroidBinding(display, config, context, GetCurrentSurface(EglDraw), GetCurrentSurface(EglRead),
            NativeLibrary.GetExport(library, "eglGetProcAddress"));
    }

    public override Result CreateSession(XR xr, Instance instance, ulong systemId, XrSession* session) =>
        CreateSession(xr, instance, systemId, session, new GraphicsBindingOpenGLESAndroidKHR
        {
            Type = StructureType.GraphicsBindingOpenglESAndroidKhr,
            Display = display,
            Config = config,
            Context = context,
        });

    public override void CheckGraphicsRequirements(XR xr, Instance instance, ulong systemId, Action<string> log)
    {
        if (!xr.TryGetInstanceExtension<KhrOpenglEsEnable>(null, instance, out var gl))
            throw new VrUnavailableException($"{OpenGlEsExtension} functions could not be loaded");
        var requirements = new GraphicsRequirementsOpenGLESKHR { Type = StructureType.GraphicsRequirementsOpenglESKhr };
        Ensure(gl.GetOpenGlesgraphicsRequirements(instance, systemId, &requirements), "xrGetOpenGLESGraphicsRequirementsKHR");
        log($"[vr] runtime needs OpenGL ES {Version(requirements.MinApiVersionSupported)} or newer");
    }

    /// <summary>GLES entry points come from libGLESv2 (core calls are exported)
    /// or from <c>eglGetProcAddress</c> (extensions such as EXT/ANGLE variants);
    /// SDL is not part of an Android app.</summary>
    public override Func<string, nint> GlProc
    {
        get
        {
            nint gles = NativeLibrary.TryLoad(LibGles, out var handle) ? handle : 0;
            var getProc = (delegate* unmanaged[Cdecl]<byte*, nint>)eglGetProc;
            return name =>
            {
                if (gles != 0 && NativeLibrary.TryGetExport(gles, name, out var address)) return address;
                byte[] bytes = System.Text.Encoding.ASCII.GetBytes(name + "\0");
                fixed (byte* p = bytes) return getProc(p);
            };
        }
    }

    public override bool IsCurrent => GetCurrentContext() == context;

    public override bool MakeCurrent() => EglMakeCurrent(display, drawSurface, readSurface, context) != 0;

    [DllImport(LibEgl, EntryPoint = "eglGetCurrentContext")] private static extern nint GetCurrentContext();
    [DllImport(LibEgl, EntryPoint = "eglGetCurrentDisplay")] private static extern nint GetCurrentDisplay();
    [DllImport(LibEgl, EntryPoint = "eglGetCurrentSurface")] private static extern nint GetCurrentSurface(int which);
    [DllImport(LibEgl, EntryPoint = "eglQueryContext")] private static extern int QueryContext(nint display, nint context, int attribute, int* value);
    [DllImport(LibEgl, EntryPoint = "eglChooseConfig")] private static extern int ChooseConfig(nint display, int* attributes, nint* configs, int size, int* count);
    [DllImport(LibEgl, EntryPoint = "eglMakeCurrent")] private static extern int EglMakeCurrent(nint display, nint draw, nint read, nint context);
}
