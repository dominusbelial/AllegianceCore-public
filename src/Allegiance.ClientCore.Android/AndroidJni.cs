using System.Runtime.InteropServices;

namespace Allegiance.ClientCore.Android;

/// <summary>
/// P1117 — the two JNI pointers the Khronos Android OpenXR loader needs before
/// anything else (<c>XR_KHR_loader_init_android</c>): the JavaVM and the Activity
/// as a <c>jobject</c>. The Activity handle comes straight off .NET Android's
/// Java peer; the VM is read out of the JNIEnv function table, where slot 219 of
/// <c>JNINativeInterface</c> is <c>GetJavaVM</c> (jni.h, JNI 1.6 — the same
/// layout on ART). .NET Android exposes the JNIEnv pointer
/// (<see cref="Java.Interop.JniEnvironment.EnvironmentPointer"/>) but no VM
/// accessor, so this is the minimal interop the brief allows.
/// </summary>
internal static unsafe class AndroidJni
{
    /// <summary><c>JNINativeInterface</c> slot of <c>GetJavaVM(JavaVM**)</c>.</summary>
    internal const int GetJavaVmSlot = 219;

    /// <summary>The process's JavaVM. Throws when the table read gives nothing —
    /// the caller falls back to the panel app rather than guessing.</summary>
    public static nint JavaVm()
    {
        nint env = Java.Interop.JniEnvironment.EnvironmentPointer;
        if (env == 0) throw new InvalidOperationException("no JNIEnv on this thread");
        nint table = Marshal.ReadIntPtr(env);
        if (table == 0) throw new InvalidOperationException("the JNIEnv has no function table");
        nint slot = Marshal.ReadIntPtr(table, GetJavaVmSlot * IntPtr.Size);
        if (slot == 0) throw new InvalidOperationException("the JNIEnv function table has no GetJavaVM");
        var getJavaVm = (delegate* unmanaged<nint, nint*, int>)slot;
        nint vm = 0;
        if (getJavaVm(env, &vm) != 0 || vm == 0) throw new InvalidOperationException("GetJavaVM returned no VM");
        return vm;
    }
}
