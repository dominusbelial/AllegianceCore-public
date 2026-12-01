using System.Runtime.InteropServices;
using Silk.NET.OpenXR;
using Silk.NET.OpenXR.Extensions.KHR;
using XrSession = Silk.NET.OpenXR.Session;

namespace Allegiance.ClientCore.Vr;

/// <summary>The game's OpenGL context as OpenXR sees it: which extensions the
/// session needs, the session graphics binding, and how to make the context
/// current again after a runtime call switched it. Captured once, on the render
/// thread, with MonoGame's context current. Windows uses WGL
/// (<c>XR_KHR_opengl_enable</c>); Linux uses GLX when SDL runs on X11 or XWayland
/// (also <c>XR_KHR_opengl_enable</c>) and EGL when it runs on native Wayland
/// (<c>XR_MNDX_egl_enable</c>, offered by Monado-based runtimes); Android uses
/// MonoGame's own EGL/GLES context (<c>XR_KHR_opengl_es_enable</c>, see
/// <see cref="GlesAndroidBinding"/>).</summary>
internal abstract unsafe class GlContextBinding
{
    public const string OpenGlExtension = "XR_KHR_opengl_enable";
    public const string EglExtension = "XR_MNDX_egl_enable";
    public const string OpenGlEsExtension = "XR_KHR_opengl_es_enable";

    /// <summary>Which capture <see cref="Capture"/> makes on a platform. Pure, so
    /// a test can pin the choice without a window, an EGL display or a phone.</summary>
    internal enum Kind
    {
        Wgl,
        GlxOrEgl,
        GlesAndroid,
        Unsupported,
    }

    internal static Kind KindFor(bool windows, bool linux, bool android) =>
        windows ? Kind.Wgl
        : android ? Kind.GlesAndroid
        : linux ? Kind.GlxOrEgl
        : Kind.Unsupported;

    /// <summary>Short name for the log ("WGL", "GLX", "EGL", "EGL/GLES").</summary>
    public abstract string Name { get; }

    /// <summary>Instance extensions the session needs; all must be offered.</summary>
    public virtual IReadOnlyList<string> Extensions => [OpenGlExtension];

    /// <summary>Why a missing extension stops VR, with the way out when there is one.</summary>
    public virtual string MissingExtensionReason(string extension) => $"the OpenXR runtime does not offer {extension}";

    /// <summary>The struct type the runtime writes into each swapchain image: a
    /// GL texture name on both desktop GL and GLES, but under the extension's own
    /// type so the runtime validates the chain.</summary>
    public virtual StructureType SwapchainImageType => StructureType.SwapchainImageOpenglKhr;

    /// <summary>True when the context is OpenGL ES (Android): the blitter's
    /// default-framebuffer queries and the swapchain formats differ there.</summary>
    public virtual bool UsesGlEs => false;

    /// <summary>How this platform hands out a GL entry point: SDL on the desktop,
    /// <c>eglGetProcAddress</c> on Android.</summary>
    public virtual Func<string, nint> GlProc => GlBlitter.SdlProc;

    /// <summary>Asks the runtime what GL/GLES version the session needs.</summary>
    public virtual void CheckGraphicsRequirements(XR xr, Instance instance, ulong systemId, Action<string> log)
    {
        if (!xr.TryGetInstanceExtension<KhrOpenglEnable>(null, instance, out var gl))
            throw new VrUnavailableException($"{OpenGlExtension} functions could not be loaded");
        var requirements = new GraphicsRequirementsOpenGLKHR { Type = StructureType.GraphicsRequirementsOpenglKhr };
        Ensure(gl.GetOpenGlgraphicsRequirements(instance, systemId, &requirements), "xrGetOpenGLGraphicsRequirementsKHR");
        log($"[vr] runtime needs OpenGL {Version(requirements.MinApiVersionSupported)} or newer");
    }

    public abstract Result CreateSession(XR xr, Instance instance, ulong systemId, XrSession* session);

    public abstract bool IsCurrent { get; }

    public abstract bool MakeCurrent();

    public static GlContextBinding Capture()
    {
        switch (KindFor(OperatingSystem.IsWindows(), OperatingSystem.IsLinux(), OperatingSystem.IsAndroid()))
        {
            case Kind.Wgl:
                return WglBinding.Capture();
            case Kind.GlesAndroid:
                return GlesAndroidBinding.Capture();
            case Kind.GlxOrEgl:
                return GlxBinding.TryCapture() ?? (GlContextBinding?)EglBinding.TryCapture()
                    ?? throw new VrUnavailableException("no GLX or EGL OpenGL context is current on the render thread");
            default:
                throw new VrUnavailableException("the VR client supports Windows, Linux and Android only");
        }
    }

    /// <summary>The session create call with a binding struct chained in.</summary>
    protected static Result CreateSession<T>(XR xr, Instance instance, ulong systemId, XrSession* session, T binding)
        where T : unmanaged
    {
        var info = new SessionCreateInfo { Type = StructureType.SessionCreateInfo, Next = &binding, SystemId = systemId };
        return xr.CreateSession(instance, &info, session);
    }

    protected static void Ensure(Result result, string call)
    {
        if (result < 0) throw new VrUnavailableException($"{call} failed: {result}");
    }

    /// <summary>XR_MAKE_VERSION encoding: major << 48, minor << 32, patch.</summary>
    protected static string Version(ulong version) => $"{version >> 48}.{(version >> 32) & 0xFFFF}.{version & 0xFFFFFFFF}";

    private sealed class WglBinding(nint hdc, nint hglrc) : GlContextBinding
    {
        public override string Name => "WGL";

        public static new WglBinding Capture()
        {
            nint hglrc = GetCurrentContext();
            nint hdc = GetCurrentDC();
            if (hglrc == 0 || hdc == 0) throw new VrUnavailableException("no OpenGL context is current on the render thread");
            return new WglBinding(hdc, hglrc);
        }

        public override Result CreateSession(XR xr, Instance instance, ulong systemId, XrSession* session) =>
            CreateSession(xr, instance, systemId, session, new GraphicsBindingOpenGLWin32KHR
            {
                Type = StructureType.GraphicsBindingOpenglWin32Khr,
                HDC = hdc,
                HGlrc = hglrc,
            });

        public override bool IsCurrent => GetCurrentContext() == hglrc;

        public override bool MakeCurrent() => WglMakeCurrent(hdc, hglrc);

        [DllImport("opengl32.dll", EntryPoint = "wglGetCurrentContext")] private static extern nint GetCurrentContext();
        [DllImport("opengl32.dll", EntryPoint = "wglGetCurrentDC")] private static extern nint GetCurrentDC();
        [DllImport("opengl32.dll", EntryPoint = "wglMakeCurrent")] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WglMakeCurrent(nint hdc, nint hglrc);
    }

    /// <summary>GLX: SDL on X11, or on XWayland under a Wayland desktop.</summary>
    private sealed class GlxBinding(nint display, nint drawable, nint context, nint fbConfig, uint visualId) : GlContextBinding
    {
        private const string LibGl = "libGL.so.1";
        private const int GlxScreen = 0x800C;
        private const int GlxFbConfigId = 0x8013;

        public override string Name => "GLX";

        public static GlxBinding? TryCapture()
        {
            nint context;
            try { context = GetCurrentContext(); }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
            if (context == 0) return null;
            nint display = GetCurrentDisplay();
            nint drawable = GetCurrentDrawable();
            if (display == 0 || drawable == 0) throw new VrUnavailableException("the current GLX context has no display or drawable");

            int screen = 0, configId = 0;
            if (QueryContext(display, context, GlxScreen, &screen) != 0 || QueryContext(display, context, GlxFbConfigId, &configId) != 0)
                throw new VrUnavailableException("glXQueryContext could not read the context's screen and framebuffer config");
            int* attributes = stackalloc int[] { GlxFbConfigId, configId, 0 };
            int count = 0;
            nint* configs = ChooseFbConfig(display, screen, attributes, &count);
            if (configs == null || count < 1) throw new VrUnavailableException($"glXChooseFBConfig found no config with id {configId}");
            nint fbConfig = configs[0];
            XFree((nint)configs);

            uint visualId = 0;
            nint visual = GetVisualFromFbConfig(display, fbConfig);
            if (visual != 0)
            {
                // XVisualInfo { Visual* visual; VisualID visualid; ... }: the id follows the pointer.
                visualId = (uint)*(nuint*)(visual + IntPtr.Size);
                XFree(visual);
            }
            return new GlxBinding(display, drawable, context, fbConfig, visualId);
        }

        public override Result CreateSession(XR xr, Instance instance, ulong systemId, XrSession* session) =>
            CreateSession(xr, instance, systemId, session, new GraphicsBindingOpenGLXlibKHR
            {
                Type = StructureType.GraphicsBindingOpenglXlibKhr,
                XDisplay = (nint*)display,
                Visualid = visualId,
                GlxFbconfig = fbConfig,
                GlxDrawable = drawable,
                GlxContext = context,
            });

        public override bool IsCurrent => GetCurrentContext() == context;

        public override bool MakeCurrent() => GlxMakeCurrent(display, drawable, context) != 0;

        [DllImport(LibGl, EntryPoint = "glXGetCurrentContext")] private static extern nint GetCurrentContext();
        [DllImport(LibGl, EntryPoint = "glXGetCurrentDisplay")] private static extern nint GetCurrentDisplay();
        [DllImport(LibGl, EntryPoint = "glXGetCurrentDrawable")] private static extern nint GetCurrentDrawable();
        [DllImport(LibGl, EntryPoint = "glXQueryContext")] private static extern int QueryContext(nint display, nint context, int attribute, int* value);
        [DllImport(LibGl, EntryPoint = "glXChooseFBConfig")] private static extern nint* ChooseFbConfig(nint display, int screen, int* attributes, int* count);
        [DllImport(LibGl, EntryPoint = "glXGetVisualFromFBConfig")] private static extern nint GetVisualFromFbConfig(nint display, nint config);
        [DllImport(LibGl, EntryPoint = "glXMakeCurrent")] private static extern int GlxMakeCurrent(nint display, nint drawable, nint context);
        [DllImport("libX11.so.6", EntryPoint = "XFree")] private static extern int XFree(nint data);
    }

    /// <summary>EGL: SDL on native Wayland. Needs XR_MNDX_egl_enable.</summary>
    private sealed class EglBinding(nint display, nint config, nint context, nint drawSurface, nint readSurface, nint getProcAddress)
        : GlContextBinding
    {
        private const string LibEgl = "libEGL.so.1";
        private const int EglConfigId = 0x3028;
        private const int EglNone = 0x3038;
        private const int EglDraw = 0x3059;
        private const int EglRead = 0x305A;

        public override string Name => "EGL";

        public override IReadOnlyList<string> Extensions => [OpenGlExtension, EglExtension];

        public override string MissingExtensionReason(string extension) => extension == EglExtension
            ? $"the game window uses EGL (native Wayland) and the OpenXR runtime does not offer {EglExtension}; start the game with SDL_VIDEODRIVER=x11 to use GLX instead"
            : base.MissingExtensionReason(extension);

        public static EglBinding? TryCapture()
        {
            nint context;
            nint library;
            try { library = NativeLibrary.Load(LibEgl); context = GetCurrentContext(); }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
            if (context == 0) return null;
            nint display = GetCurrentDisplay();
            int configId = 0, count = 0;
            if (QueryContext(display, context, EglConfigId, &configId) == 0)
                throw new VrUnavailableException("eglQueryContext could not read the context's config id");
            int* attributes = stackalloc int[] { EglConfigId, configId, EglNone };
            nint config;
            if (ChooseConfig(display, attributes, &config, 1, &count) == 0 || count < 1)
                throw new VrUnavailableException($"eglChooseConfig found no config with id {configId}");
            return new EglBinding(display, config, context, GetCurrentSurface(EglDraw), GetCurrentSurface(EglRead),
                NativeLibrary.GetExport(library, "eglGetProcAddress"));
        }

        public override Result CreateSession(XR xr, Instance instance, ulong systemId, XrSession* session) =>
            CreateSession(xr, instance, systemId, session, new GraphicsBindingEGLMNDX
            {
                Type = StructureType.GraphicsBindingEglMndx,
                GetProcAddress = (void*)getProcAddress,
                Display = display,
                Config = config,
                Context = context,
            });

        public override bool IsCurrent => GetCurrentContext() == context;

        public override bool MakeCurrent() => EglMakeCurrent(display, drawSurface, readSurface, context) != 0;

        [DllImport(LibEgl, EntryPoint = "eglGetCurrentContext")] private static extern nint GetCurrentContext();
        [DllImport(LibEgl, EntryPoint = "eglGetCurrentDisplay")] private static extern nint GetCurrentDisplay();
        [DllImport(LibEgl, EntryPoint = "eglGetCurrentSurface")] private static extern nint GetCurrentSurface(int which);
        [DllImport(LibEgl, EntryPoint = "eglQueryContext")] private static extern int QueryContext(nint display, nint context, int attribute, int* value);
        [DllImport(LibEgl, EntryPoint = "eglChooseConfig")] private static extern int ChooseConfig(nint display, int* attributes, nint* configs, int size, int* count);
        [DllImport(LibEgl, EntryPoint = "eglMakeCurrent")] private static extern int EglMakeCurrent(nint display, nint draw, nint read, nint context);
    }
}
