using System.Runtime.InteropServices;
using StArray.ModManager.RuntimeAbstractions;

namespace StArray.ModManager.Remake.Tests;

[TestFixture]
public sealed class UnityFluentApiTests
{
    [Test]
    public void FluentCallSelectsExactSignatureAndMarshalsValueAndReferenceArguments()
    {
        int actual = 0;
        var sum = new FakeMethod("Sum", isStatic: true, 2, (_, args) =>
        {
            actual = Marshal.ReadInt32(args![0]) + Marshal.ReadInt32(args[1]);
            return 0;
        }) { UnboxedResult = 42 };
        var echo = new FakeMethod("Echo", isStatic: true, 1, (_, args) => args![0]);
        var (api, _) = CreateApi(sum, echo);

        int result = api.Assembly("Assembly-CSharp")
            .Class("Game", "Player")
            .Method("Sum")
            .WithParameterTypes("System.Int32", "System.Int32")
            .Static()
            .WithArguments(RuntimeArgument.FromValue(17), RuntimeArgument.FromValue(25))
            .InvokeUnbox<int>();

        Assert.That((actual, result), Is.EqualTo((42, 42)));

        var targetObject = new RuntimeObject((nint)0x7654);
        var echoResult = api.Assembly("Assembly-CSharp")
            .Class("Game", "Player")
            .Method("Echo")
            .WithParameterCount(1)
            .Static()
            .WithArguments(RuntimeArgument.FromObject(targetObject))
            .InvokeObject();
        Assert.That(echoResult?.Ptr, Is.EqualTo(targetObject.Ptr), "Reference arguments are passed as target object pointers, not pointer-to-pointer storage.");
    }

    [Test]
    public void FluentInstanceMethodsAndFieldsRequireExplicitTargets()
    {
        var inspect = new FakeMethod("Inspect", isStatic: false, 0, (_, _) => 0);
        var field = new FakeField("Health", isStatic: false) { Value = 17 };
        var (api, _) = CreateApi([inspect], [field]);
        var player = new RuntimeObject((nint)0x4567);
        var type = api.Assembly("Assembly-CSharp").Class("Game", "Player");

        Assert.Throws<InvalidOperationException>(() => type.Method("Inspect").WithParameterCount(0).Invoke());
        Assert.Throws<ArgumentException>(() => type.Method("Inspect").WithParameterCount(0).On((nint)0));
        Assert.Throws<InvalidOperationException>(() => type.Field("Health").Static());
        Assert.DoesNotThrow(() => type.Method("Inspect").WithParameterCount(0).On(player));
        var access = type.Field("Health").On(player);
        Assert.That(access.Get<int>(), Is.EqualTo(17));
        access.Set(99);

        Assert.That((field.LastTarget, field.Value), Is.EqualTo((player.Ptr, 99)));
    }

    [Test]
    public void FluentLookupReportsMissingTypesMethodsAndInvalidArity()
    {
        var method = new FakeMethod("One", isStatic: true, 1, (_, _) => 0);
        var (api, _) = CreateApi(method);
        var type = api.Assembly("Assembly-CSharp").Class("Game", "Player");

        Assert.Throws<TypeLoadException>(() => api.Assembly("Assembly-CSharp").Class("Game", "Missing"));
        Assert.Throws<MissingMethodException>(() => type.Method("Missing").WithParameterCount(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => type.Method("One").WithParameterCount(-1));
        Assert.Throws<InvalidOperationException>(() => type.Method("One").WithParameterCount(1).Invoke());
        Assert.Throws<ArgumentException>(() => type.Method("One").WithParameterCount(1)
            .Static().WithArguments().Invoke());
    }

    [Test]
    public void FluentLookupDisambiguatesOverloadsByParameterType()
    {
        var integer = new FakeMethod("Parse", isStatic: true, 1, (_, _) => 0)
        {
            ParamTypes = ["System.Int32"],
            UnboxedResult = 1
        };
        var text = new FakeMethod("Parse", isStatic: true, 1, (_, _) => 0)
        {
            ParamTypes = ["System.String"],
            UnboxedResult = 2
        };
        var (api, _) = CreateApi(integer, text);

        int result = api.Assembly("Assembly-CSharp")
            .Class("Game", "Player")
            .Method("Parse")
            .WithParameterTypes("System.String")
            .Static()
            .WithArguments(RuntimeArgument.FromObject(null))
            .InvokeUnbox<int>();

        Assert.That(result, Is.EqualTo(2));
    }

    private static (UnityApi Api, FakeClass Class) CreateApi(params FakeMethod[] methods) => CreateApi(methods, []);

    private static (UnityApi Api, FakeClass Class) CreateApi(FakeMethod[] methods, FakeField[] fields)
    {
        var type = new FakeClass(methods, fields);
        var assembly = new FakeAssembly(type);
        return (new UnityApi(new FakeDomain(assembly)), type);
    }

    private sealed class FakeDomain(FakeAssembly assembly) : IAppDomain
    {
        public nint Ptr => 1;
        public bool IsValid => true;
        public IRuntimeAssembly? OpenAssembly(string name) => name == "Assembly-CSharp" ? assembly : null;
        public IReadOnlyList<IRuntimeAssembly> GetAssemblies() => [assembly];
        public nint NewString(string str) => throw new NotSupportedException();
        public nint NewArray(nint elementClass, int length) => throw new NotSupportedException();
    }

    private sealed class FakeAssembly(FakeClass type) : IRuntimeAssembly
    {
        public nint Ptr => 2;
        public bool IsValid => true;
        public string? Name => "Assembly-CSharp";
        public string? Filename => null;
        public IRuntimeClass? GetClass(string namespaze, string name) => namespaze == "Game" && name == "Player" ? type : null;
    }

    private sealed class FakeClass(FakeMethod[] methods, FakeField[] fields) : IRuntimeClass
    {
        public nint Ptr => 3;
        public bool IsValid => true;
        public string? Name => "Player";
        public string? Namespace => "Game";
        public bool IsValueType => false;
        public int ValueSize => nint.Size;
        public nint GetTypeObject() => Ptr;
        public IRuntimeMethod? GetMethod(string name, int paramCount) => methods.FirstOrDefault(m => m.Name == name && m.ParamCount == (uint)paramCount);
        public IRuntimeMethod? GetMethod(string name, params string[] paramTypes) => methods.FirstOrDefault(m =>
            m.Name == name && m.ParamTypes.SequenceEqual(paramTypes));
        public IRuntimeField? GetField(string name) => fields.FirstOrDefault(f => f.Name == name);
        public nint New() => 0x1234;
    }

    private sealed class FakeMethod(string name, bool isStatic, uint paramCount, Func<nint, nint[]?, nint> invoke) : IRuntimeMethod
    {
        public string? Name => name;
        public nint Ptr => 4;
        public bool IsValid => true;
        public nint FunctionPtr => 0;
        public uint ParamCount { get; } = paramCount;
        public bool IsStatic { get; } = isStatic;
        public bool IsGeneric => false;
        public string? ReturnTypeName => "System.Int32";
        public nint GetReflectionObject() => Ptr;
        public string[] ParamTypes { get; init; } = paramCount switch
        {
            0 => [],
            1 => ["System.Int32"],
            2 => ["System.Int32", "System.Int32"],
            _ => []
        };
        public object? UnboxedResult { get; init; }
        public nint Invoke(nint obj, nint[]? args = null) => invoke(obj, args);
        public nint InvokeStatic(nint[]? args = null) => invoke(0, args);
        public T InvokeUnbox<T>(nint obj, nint[]? args = null) where T : unmanaged
        {
            _ = invoke(obj, args);
            return UnboxedResult is null ? default : (T)UnboxedResult;
        }
        public T InvokeStaticUnbox<T>(nint[]? args = null) where T : unmanaged => InvokeUnbox<T>(0, args);
    }

    private sealed class FakeField(string name, bool isStatic) : IRuntimeField
    {
        private int _value;
        public nint Ptr => 5;
        public bool IsValid => true;
        public string? Name => name;
        public uint Offset => 0;
        public bool IsStatic { get; } = isStatic;
        public string? TypeName => "System.Int32";
        public int Value { get => _value; set => _value = value; }
        public nint LastTarget { get; private set; }
        public unsafe T GetValue<T>(nint obj) where T : unmanaged
        {
            LastTarget = obj;
            if (typeof(T) != typeof(int)) throw new ArgumentException("Test fake only supports Int32.");
            return (T)(object)_value;
        }
        public unsafe void SetValue<T>(nint obj, T value) where T : unmanaged
        {
            LastTarget = obj;
            if (typeof(T) != typeof(int)) throw new ArgumentException("Test fake only supports Int32.");
            _value = (int)(object)value;
        }
    }
}
