using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Backend.Common.Lifetimes;

namespace StArray.ModManager.Remake.Tests;

[NonParallelizable]
public sealed unsafe class SeamHookTests
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Read(byte* value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int OtherRead(byte* value);

    [Test]
    public void PreparedOriginalAndRetiredOwnerRemainCallableAndNextOwnerReusesEntry()
    {
        nint code = NativeHookTestCode.AllocateByteReader();
        using var coordinator = new SeamCooperativeCoordinator();
        var factory = new SeamNativeHookFactory(coordinator);
        byte input = 7;
        using var first = factory.Create(code, new Read(value => *value + 10));
        Assert.That(first.Original(&input), Is.EqualTo(7));
        Assert.That(Call(code, &input), Is.EqualTo(7));
        Assert.Throws<InvalidOperationException>(() => factory.Create(code, new Read(value => *value)));
        first.Enable();
        Assert.That(Call(code, &input), Is.EqualTo(17));
        first.Dispose();
        Assert.That(Call(code, &input), Is.EqualTo(7));
        Assert.That(first.Original(&input), Is.EqualTo(7));
        using var second = new SeamNativeHookFactory(coordinator).Create(code, new Read(value => *value + 20));
        second.Enable();
        first.Dispose();
        Assert.That(Call(code, &input), Is.EqualTo(27));
        second.Disable();
        Assert.That(Call(code, &input), Is.EqualTo(7));
        second.Enable();
        Assert.That(Call(code, &input), Is.EqualTo(27));
        ((IQuiescentResource)second).Quiesce();
        Assert.Throws<InvalidOperationException>(second.Enable);
        Assert.That(Call(code, &input), Is.EqualTo(7));
    }

    [Test]
    public void FailedFirstPatchCanRetryWithoutPublishingDetour()
    {
        nint code = NativeHookTestCode.AllocateByteReader();
        var coordinator = new RetryCoordinator();
        using var hook = new SeamNativeHookFactory(coordinator).Create(code, new Read(value => *value + 100));
        byte input = 9;
        Assert.Throws<TimeoutException>(hook.Enable);
        Assert.That(Call(code, &input), Is.EqualTo(9));
        coordinator.Fail = false;
        hook.Enable();
        Assert.That(Call(code, &input), Is.EqualTo(109));
        hook.Disable(); hook.Enable();
        Assert.That(coordinator.Attempts, Is.EqualTo(2), "Soft routing must not reenter the first-patch coordinator.");
    }

    [Test]
    public void RetainedEntryRejectsDifferentSignatureAndCoordinator()
    {
        nint code = NativeHookTestCode.AllocateByteReader();
        using var coordinator = new SeamCooperativeCoordinator();
        using var other = new SeamCooperativeCoordinator();
        var factory = new SeamNativeHookFactory(coordinator);
        using var first = factory.Create(code, new Read(value => *value));
        first.Dispose();
        Assert.Throws<InvalidOperationException>(() => factory.Create(code, new OtherRead(value => *value)));
        Assert.Throws<InvalidOperationException>(() => new SeamNativeHookFactory(other).Create(code, new Read(value => *value)));
    }

    [Test]
    public void NativeCoordinatorMarshalsContextAndLeaseAndPropagatesFailure()
    {
        _enterStatus = 0; _leaves = 0;
        var coordinator = new UnmanagedSeamPatchCoordinator(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, int, nint*, int>)&Enter,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&Leave, 123);
        using (coordinator.EnterPatch(new(456, 7, SeamPatchOperation.Install)))
            Assert.That(_received, Is.EqualTo(((nint)123, (nint)456, 7, 0)));
        Assert.That(_leaves, Is.EqualTo(1));
        _enterStatus = 42;
        Assert.Throws<InvalidOperationException>(() => coordinator.EnterPatch(new(456, 7, SeamPatchOperation.Install)));
        Assert.That(_leaves, Is.EqualTo(1));
    }

    [Test]
    public void DefaultPlatformFactoryRefusesFirstPatchWithoutHostCoordination()
    {
        nint code = NativeHookTestCode.AllocateByteReader();
        using var hook = new SeamNativeHookFactory().Create(code, new Read(value => *value + 100));
        byte input = 9;
        var error = Assert.Throws<InvalidOperationException>(hook.Enable);
        Assert.That(error!.Message, Does.Contain("Configure SeamPatching"));
        Assert.That(Call(code, &input), Is.EqualTo(9));
        Assert.That(hook.Original(&input), Is.EqualTo(9));
    }

    private static int Call(nint code, byte* value) => ((delegate* unmanaged[Cdecl]<byte*, int>)code)(value);
    private static int _enterStatus, _leaves;
    private static (nint State, nint Address, int Length, int Operation) _received;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Enter(nint state, nint address, int length, int operation, nint* lease)
    { _received = (state, address, length, operation); *lease = 789; return _enterStatus; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Leave(nint state, nint lease)
    { if (state != 123 || lease != 789) return 1; _leaves++; return 0; }

    private sealed class RetryCoordinator : ISeamPatchCoordinator
    {
        private readonly SeamCooperativeCoordinator _inner = new();
        public bool Fail = true;
        public int Attempts;
        public IDisposable EnterPatch(SeamPatchContext context)
        { Attempts++; if (Fail) throw new TimeoutException("Controlled first patch failure."); return _inner.EnterPatch(context); }
    }
}
