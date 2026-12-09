using System.Runtime.InteropServices;

namespace StArray.ModManager.Il2Cpp;

/// <summary>GC handle C ABI changed from uint32_t in Unity 2022 to a pointer token in Unity 6.</summary>
public enum Il2CppGcHandleAbi { LegacyUInt32, PointerSized }

public unsafe partial class Il2CppFunctions
{
    private static readonly object GcHandleGate = new();
    private static Il2CppGcHandleAbi _gcHandleAbi;
    private static bool _gcHandleAbiBound;

    /// <summary>Choose before the first GC handle call; the default matches Unity 2022 and older.</summary>
    public static void ConfigureGcHandleAbi(Il2CppGcHandleAbi abi)
    {
        if (!Enum.IsDefined(abi)) throw new ArgumentOutOfRangeException(nameof(abi));
        lock (GcHandleGate)
        {
            if (_gcHandleAbiBound && _gcHandleAbi != abi)
                throw new InvalidOperationException("The target GC handle ABI is already bound; it cannot change while native handles may exist.");
            _gcHandleAbi = abi;
        }
    }

    private static Il2CppGcHandleAbi BindGcHandleAbi()
    {
        lock (GcHandleGate) { _gcHandleAbiBound = true; return _gcHandleAbi; }
    }

    public static nint il2cpp_gchandle_new(nint obj, bool pinned) => BindGcHandleAbi() == Il2CppGcHandleAbi.PointerSized
        ? GcHandleNewPointer(obj, pinned) : unchecked((nint)(nuint)GcHandleNew32(obj, pinned));

    public static nint il2cpp_gchandle_new_weakref(nint obj, bool track_resurrection) => BindGcHandleAbi() == Il2CppGcHandleAbi.PointerSized
        ? GcHandleNewWeakPointer(obj, track_resurrection) : unchecked((nint)(nuint)GcHandleNewWeak32(obj, track_resurrection));

    public static nint il2cpp_gchandle_get_target(nint gchandle) => BindGcHandleAbi() == Il2CppGcHandleAbi.PointerSized
        ? GcHandleGetTargetPointer(gchandle) : GcHandleGetTarget32(ToLegacyHandle(gchandle));

    public static void il2cpp_gchandle_free(nint gchandle)
    {
        if (BindGcHandleAbi() == Il2CppGcHandleAbi.PointerSized) GcHandleFreePointer(gchandle);
        else GcHandleFree32(ToLegacyHandle(gchandle));
    }

    private static uint ToLegacyHandle(nint value) => checked((uint)(nuint)value);

    [DllImport("IL2CPP_LIBRARY_NAME", EntryPoint = "il2cpp_gchandle_new", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern uint GcHandleNew32(nint obj, [MarshalAs(UnmanagedType.I1)] bool pinned);
    [DllImport("IL2CPP_LIBRARY_NAME", EntryPoint = "il2cpp_gchandle_new", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern nint GcHandleNewPointer(nint obj, [MarshalAs(UnmanagedType.I1)] bool pinned);
    [DllImport("IL2CPP_LIBRARY_NAME", EntryPoint = "il2cpp_gchandle_new_weakref", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern uint GcHandleNewWeak32(nint obj, [MarshalAs(UnmanagedType.I1)] bool trackResurrection);
    [DllImport("IL2CPP_LIBRARY_NAME", EntryPoint = "il2cpp_gchandle_new_weakref", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern nint GcHandleNewWeakPointer(nint obj, [MarshalAs(UnmanagedType.I1)] bool trackResurrection);
    [DllImport("IL2CPP_LIBRARY_NAME", EntryPoint = "il2cpp_gchandle_get_target", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern nint GcHandleGetTarget32(uint handle);
    [DllImport("IL2CPP_LIBRARY_NAME", EntryPoint = "il2cpp_gchandle_get_target", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern nint GcHandleGetTargetPointer(nint handle);
    [DllImport("IL2CPP_LIBRARY_NAME", EntryPoint = "il2cpp_gchandle_free", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void GcHandleFree32(uint handle);
    [DllImport("IL2CPP_LIBRARY_NAME", EntryPoint = "il2cpp_gchandle_free", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void GcHandleFreePointer(nint handle);
}
