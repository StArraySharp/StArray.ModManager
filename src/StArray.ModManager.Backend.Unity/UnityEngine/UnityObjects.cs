using StArray.ModManager.RuntimeAbstractions;

namespace StArray.ModManager.UnityEngine;

/// <summary>Target UnityEngine API wrappers; call object operations from Unity's actual main thread.</summary>
internal static class UnityApi
{
    internal static IRuntimeClass Class(string name)
    {
        var domain = RuntimeManager.GetDomain() ?? throw new InvalidOperationException("The Unity runtime is not ready.");
        return domain.OpenAssembly("UnityEngine.CoreModule")?.GetClass("UnityEngine", name)
            ?? domain.OpenAssembly("UnityEngine")?.GetClass("UnityEngine", name)
            ?? throw new TypeLoadException($"UnityEngine.{name}");
    }
    internal static IRuntimeMethod Method(string type, string name, params string[] parameters) =>
        Class(type).GetMethod(name, parameters) ?? throw new MissingMethodException($"UnityEngine.{type}", name);
}

public class UnityObject(nint ptr) : UnmanagedObject(ptr)
{
    public bool IsAlive
    {
        get
        {
            if (Ptr == 0) return false;
            using var attachment = RuntimeManager.Attach();
            return UnityApi.Method("Object", "op_Implicit", "UnityEngine.Object").InvokeStaticUnbox<byte>([Ptr]) != 0;
        }
    }
    public string Name
    {
        get
        {
            using var attachment = RuntimeManager.Attach();
            nint value = new RuntimeObject(Ptr).Invoke("get_name");
            if (value == 0) return "";
            using var root = new RuntimeGcHandle(value, pinned: true);
            return new RuntimeString(root.Target).ToString();
        }
        set
        {
            using var attachment = RuntimeManager.Attach();
            var method = RuntimeManager.GetObjectClass(Ptr)?.GetMethod("set_name", "System.String")
                ?? throw new MissingMethodException("Object.set_name(System.String)");
            var name = RuntimeString.New(value);
            using var root = new RuntimeGcHandle(name.Ptr, pinned: true);
            method.Invoke(Ptr, [root.Target]);
        }
    }
    public int InstanceId => new RuntimeObject(Ptr).InvokeUnbox<int>("GetInstanceID");
    public static void Destroy(UnityObject value)
    {
        ArgumentNullException.ThrowIfNull(value);
        using var attachment = RuntimeManager.Attach();
        UnityApi.Method("Object", "Destroy", "UnityEngine.Object").InvokeStatic([value.Ptr]);
    }
}

public class Component(nint ptr) : UnityObject(ptr)
{
    public GameObject? GameObject => Wrap<GameObject>(new RuntimeObject(Ptr).Invoke("get_gameObject"));
    public Transform? Transform => Wrap<Transform>(new RuntimeObject(Ptr).Invoke("get_transform"));
}

public sealed class GameObject(nint ptr) : UnityObject(ptr)
{
    public Transform? Transform => Wrap<Transform>(new RuntimeObject(Ptr).Invoke("get_transform"));
    public bool ActiveSelf => new RuntimeObject(Ptr).InvokeUnbox<byte>("get_activeSelf") != 0;
    public unsafe void SetActive(bool active)
    {
        byte value = active ? (byte)1 : (byte)0;
        new RuntimeObject(Ptr).InvokeVoid("SetActive", 1, [(nint)(&value)]);
    }
    public static GameObject? Find(string name)
    {
        using var attachment = RuntimeManager.Attach();
        var method = UnityApi.Method("GameObject", "Find", "System.String");
        var text = RuntimeString.New(name);
        using var root = new RuntimeGcHandle(text.Ptr, pinned: true);
        return Wrap<GameObject>(method.InvokeStatic([root.Target]));
    }
    public Component? GetComponent(string typeName)
    {
        using var attachment = RuntimeManager.Attach();
        var method = RuntimeManager.GetObjectClass(Ptr)?.GetMethod("GetComponent", "System.String")
            ?? throw new MissingMethodException("GameObject.GetComponent(System.String)");
        var text = RuntimeString.New(typeName);
        using var root = new RuntimeGcHandle(text.Ptr, pinned: true);
        return Wrap<Component>(method.Invoke(Ptr, [root.Target]));
    }
}

public sealed class Transform(nint ptr) : Component(ptr)
{
    public unsafe Vector3 Position
    {
        get => new RuntimeObject(Ptr).InvokeUnbox<Vector3>("get_position");
        set { var copy = value; new RuntimeObject(Ptr).InvokeVoid("set_position", 1, [(nint)(&copy)]); }
    }
    public unsafe Vector3 LocalPosition
    {
        get => new RuntimeObject(Ptr).InvokeUnbox<Vector3>("get_localPosition");
        set { var copy = value; new RuntimeObject(Ptr).InvokeVoid("set_localPosition", 1, [(nint)(&copy)]); }
    }
    public unsafe Quaternion Rotation
    {
        get => new RuntimeObject(Ptr).InvokeUnbox<Quaternion>("get_rotation");
        set { var copy = value; new RuntimeObject(Ptr).InvokeVoid("set_rotation", 1, [(nint)(&copy)]); }
    }
    public Transform? Parent => Wrap<Transform>(new RuntimeObject(Ptr).Invoke("get_parent"));
    public int ChildCount => new RuntimeObject(Ptr).InvokeUnbox<int>("get_childCount");
    public unsafe Transform? GetChild(int index) => Wrap<Transform>(new RuntimeObject(Ptr).Invoke("GetChild", 1, [(nint)(&index)]));
}

public sealed class Camera(nint ptr) : Component(ptr)
{
    public static Camera? Main
    {
        get { using var attachment = RuntimeManager.Attach(); return Wrap<Camera>(UnityApi.Method("Camera", "get_main").InvokeStatic()); }
    }
    public unsafe Vector3 WorldToScreenPoint(Vector3 position)
    {
        using var attachment = RuntimeManager.Attach();
        var method = RuntimeManager.GetObjectClass(Ptr)?.GetMethod("WorldToScreenPoint", "UnityEngine.Vector3")
            ?? throw new MissingMethodException("Camera.WorldToScreenPoint(UnityEngine.Vector3)");
        return method.InvokeUnbox<Vector3>(Ptr, [(nint)(&position)]);
    }
}

public static class Screen
{
    public static int Width { get { using var attachment = RuntimeManager.Attach(); return UnityApi.Method("Screen", "get_width").InvokeStaticUnbox<int>(); } }
    public static int Height { get { using var attachment = RuntimeManager.Attach(); return UnityApi.Method("Screen", "get_height").InvokeStaticUnbox<int>(); } }
}

public static class Time
{
    public static float DeltaTime { get { using var attachment = RuntimeManager.Attach(); return UnityApi.Method("Time", "get_deltaTime").InvokeStaticUnbox<float>(); } }
    public static int FrameCount { get { using var attachment = RuntimeManager.Attach(); return UnityApi.Method("Time", "get_frameCount").InvokeStaticUnbox<int>(); } }
}
