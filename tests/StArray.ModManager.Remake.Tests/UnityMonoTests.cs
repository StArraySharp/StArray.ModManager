using System.Runtime.InteropServices;
using StArray.ModManager.Mono;
using StArray.ModManager.RuntimeAbstractions;

namespace StArray.ModManager.Remake.Tests;

[TestFixture, NonParallelizable]
public sealed class UnityMonoTests
{
    [Test]
    public void AssemblyNameNormalizationOnlyRemovesExplicitManagedFileExtensions()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MonoDomain.NormalizeAssemblyName("UnityEngine.CoreModule"), Is.EqualTo("UnityEngine.CoreModule"));
            Assert.That(MonoDomain.NormalizeAssemblyName("UnityEngine.CoreModule.dll"), Is.EqualTo("UnityEngine.CoreModule"));
            Assert.That(MonoDomain.NormalizeAssemblyName("UnityEngine.CoreModule.DLL"), Is.EqualTo("UnityEngine.CoreModule"));
            Assert.That(MonoDomain.NormalizeAssemblyName(Path.Combine("Managed", "Game.Main.exe")), Is.EqualTo("Game.Main"));
            Assert.That(MonoDomain.NormalizeAssemblyName("Game.Win32"), Is.EqualTo("Game.Win32"));
            Assert.That(MonoDomain.NormalizeAssemblyName(null), Is.Null);
            Assert.That(MonoDomain.NormalizeAssemblyName("UnityEngine.CoreModule"), Is.Not.EqualTo(MonoDomain.NormalizeAssemblyName("UnityEngine.dll")));
        });
    }

    [Test]
    public void DomainIsCachedButZeroDomainIsRetried()
    {
        var api = new FakeMonoApi { Domain = 0 };
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        Assert.That(MonoDomain.Current, Is.Null);
        api.Domain = 0x1000;
        var domain = MonoDomain.Current;
        Assert.That(domain, Is.Not.Null);
        Assert.That(MonoDomain.Current, Is.SameAs(domain));
        Assert.That(api.DomainCalls, Is.EqualTo(2));
    }

    [Test]
    public void DifferentWrappersBalanceNestedAttachmentsOnOneThread()
    {
        var api = new FakeMonoApi();
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        var first = MonoDomain.Current!;
        var second = new MonoDomain(first.Ptr);
        first.ThreadAttach();
        second.ThreadAttach();
        first.ThreadDetach();
        Assert.That(api.AttachCalls, Is.EqualTo(1));
        Assert.That(api.DetachCalls, Is.Zero);
        second.ThreadDetach();
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public void UnityOwnedMonoThreadIsNeverDetached()
    {
        var api = new FakeMonoApi { ExistingThread = 0x4444 };
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        using (MonoDomain.Current!.Attach())
        using (MonoDomain.Current!.Attach()) { }
        Assert.That(api.AttachCalls, Is.Zero);
        Assert.That(api.DetachCalls, Is.Zero);
    }

    [Test]
    public void FailedAttachmentDoesNotPoisonLaterRetry()
    {
        var api = new FakeMonoApi { AttachedThread = 0 };
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        Assert.Throws<InvalidOperationException>(() => MonoDomain.Current!.ThreadAttach());
        api.AttachedThread = 0x1234;
        using (MonoDomain.Current!.Attach()) { }
        Assert.That(api.AttachCalls, Is.EqualTo(2));
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public void FailedDetachPreservesOwnershipForRetry()
    {
        var api = new FakeMonoApi { FailDetach = true };
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        var attachment = MonoDomain.Current!.Attach();
        Assert.Throws<InvalidOperationException>(attachment.Dispose);
        api.FailDetach = false;
        attachment.Dispose();
        attachment.Dispose();
        Assert.That(api.DetachCalls, Is.EqualTo(2));
    }

    [Test]
    public void AttachmentCannotBeDisposedFromAnotherThread()
    {
        var api = new FakeMonoApi();
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        var attachment = MonoDomain.Current!.Attach();
        var foreign = Task.Factory.StartNew(() => Assert.Throws<InvalidOperationException>(attachment.Dispose),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.That(foreign.Wait(TimeSpan.FromSeconds(5)), Is.True);
        Assert.That(api.DetachCalls, Is.Zero);
        attachment.Dispose();
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public void DifferentDomainCannotTakeOverAnActiveAttachment()
    {
        var api = new FakeMonoApi();
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        using (MonoDomain.Current!.Attach())
            Assert.Throws<InvalidOperationException>(() => new MonoDomain(0x9999).ThreadAttach());
        Assert.That(api.AttachCalls, Is.EqualTo(1));
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ReferenceFieldSetterPassesTheObjectNotTheAddressOfItsPointer(bool isStatic)
    {
        var api = new FakeMonoApi { ReferenceField = true, StorageSize = nint.Size, Flags = isStatic ? 0x10u : 0u };
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        new MonoField(0x3000).SetValue(0x4000, (nint)0x5000);
        Assert.Multiple(() =>
        {
            Assert.That(api.LastSetPointer, Is.EqualTo((nint)0x5000));
            Assert.That(api.LastSetWasStatic, Is.EqualTo(isStatic));
            Assert.That(api.ParentCalls, Is.EqualTo(isStatic ? 1 : 0));
            Assert.That(api.LastVtableClass, Is.EqualTo(isStatic ? (nint)0x6000 : 0));
            Assert.That(api.AttachCalls, Is.EqualTo(1));
            Assert.That(api.DetachCalls, Is.EqualTo(1));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ValueFieldSetterPassesStorageAndReadUsesMetadataApi(bool isStatic)
    {
        var api = new FakeMonoApi { Flags = isStatic ? 0x10u : 0u, FieldValue = 456 };
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        var field = new MonoField(0x3000, 0x7000);
        field.SetValue(0x4000, 123);
        Assert.That(api.LastSetInteger, Is.EqualTo(123));
        Assert.That(field.GetValue<int>(0x4000), Is.EqualTo(456));
        Assert.That(api.LastSetWasStatic, Is.EqualTo(isStatic));
        Assert.That(api.ParentCalls, Is.EqualTo(isStatic ? 2 : 0));
        Assert.That(api.LastVtableClass, Is.EqualTo(isStatic ? (nint)0x6000 : 0),
            "Inherited static fields must use their declaring class, not the class used for lookup.");
    }

    [Test]
    public void FieldSizeMismatchIsRejectedBeforeNativeWritesToTheStack()
    {
        var api = new FakeMonoApi { StorageSize = 8 };
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        var field = new MonoField(0x3000);
        Assert.Throws<ArgumentException>(() => field.GetValue<int>(0x4000));
        Assert.Throws<ArgumentException>(() => field.SetValue(0x4000, 123));
        Assert.That(api.FieldGetCalls, Is.Zero);
        Assert.That(api.FieldSetCalls, Is.Zero);
        Assert.That(api.DetachCalls, Is.EqualTo(2));
    }

    [Test]
    public void InstanceFieldRejectsNullObject()
    {
        var api = new FakeMonoApi();
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        var field = new MonoField(0x3000);
        Assert.Throws<ArgumentException>(() => field.GetValue<int>(0));
        Assert.Throws<ArgumentException>(() => field.SetValue(0, 123));
        Assert.That(api.FieldGetCalls, Is.Zero);
        Assert.That(api.FieldSetCalls, Is.Zero);
    }

    [Test]
    public void RuntimeInvokePreservesArgumentsAndSurfacesTargetExceptionWhileDetaching()
    {
        var api = new FakeMonoApi { Exception = 0xeeee };
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        var method = new MonoMethod(0x3333);
        var failure = Assert.Throws<MonoInvocationException>(() => method.Invoke(0x4444, [0x5555, 0x6666]));
        Assert.Multiple(() =>
        {
            Assert.That(failure!.NativeException, Is.EqualTo((nint)0xeeee));
            Assert.That(failure.Message, Does.Contain("fake target exception"));
            Assert.That(api.LastMethod, Is.EqualTo((nint)0x3333));
            Assert.That(api.LastObject, Is.EqualTo((nint)0x4444));
            Assert.That(api.LastArguments, Is.EqualTo(new nint[] { 0x5555, 0x6666 }));
            Assert.That(api.DetachCalls, Is.EqualTo(1));
        });
    }

    [Test]
    public void ExceptionFormattingFailureDoesNotHideTargetExceptionOrLeakAttachment()
    {
        var api = new FakeMonoApi { Exception = 0xeeee, FailFormatting = true };
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        var failure = Assert.Throws<MonoInvocationException>(() => new MonoMethod(0x3333).InvokeStatic());
        Assert.That(failure!.Message, Does.Contain("formatting failed"));
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public unsafe void UnboxingKeepsOneAttachmentThroughInvokeAndValueRead()
    {
        int value = 123456;
        var api = new FakeMonoApi { InvokeResult = 0xaaaa, Unboxed = (nint)(&value) };
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        Assert.That(new MonoMethod(0x3333).InvokeStaticUnbox<int>(), Is.EqualTo(value));
        Assert.That(api.AttachCalls, Is.EqualTo(1));
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public void NewStringPassesUtf16AndEmbeddedNullToTheNativeAdapter()
    {
        const string value = "Unity\0模组 😀";
        var api = new FakeMonoApi();
        using var replacement = MonoRuntimeApi.OverrideForTesting(api);
        Assert.That(MonoDomain.Current!.NewString(value), Is.EqualTo((nint)0x7777));
        Assert.That(api.LastString, Is.EqualTo(value));
        Assert.That(api.AttachCalls, Is.EqualTo(1));
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [TestCase(0x0e, true)]
    [TestCase(0x12, true)]
    [TestCase(0x14, true)]
    [TestCase(0x1c, true)]
    [TestCase(0x1d, true)]
    [TestCase(0x0f, false)]
    [TestCase(0x11, false)]
    public void ReferenceTypeClassificationDoesNotTreatNativePointersOrStructsAsObjects(int code, bool expected)
        => Assert.That(NativeMonoRuntimeApi.IsDirectReferenceType(code), Is.EqualTo(expected));

    [Test]
    public void AssemblyCallbackFailureDoesNotCrossNativeBoundaryOrSkipOtherSubscribers()
    {
        int called = 0;
        Action<string, nint> failing = (_, _) => throw new InvalidOperationException("subscriber marker");
        Action<string, nint> succeeding = (_, _) => called++;
        MonoDomain.AssemblyLoad += failing;
        MonoDomain.AssemblyLoad += succeeding;
        try
        {
            Assert.DoesNotThrow(() => MonoDomain.OnAssemblyLoad("Assembly-CSharp", 0x1234));
            Assert.That(called, Is.EqualTo(1));
        }
        finally { MonoDomain.AssemblyLoad -= failing; MonoDomain.AssemblyLoad -= succeeding; }
    }

    private sealed unsafe class FakeMonoApi : IMonoRuntimeApi
    {
        internal nint Domain = 0x1000, ExistingThread, AttachedThread = 0x2000;
        internal nint Exception, InvokeResult, Unboxed;
        internal uint Flags;
        internal int StorageSize = 4, FieldValue;
        internal bool ReferenceField, FailDetach, FailFormatting;
        internal int DomainCalls, AttachCalls, DetachCalls, ParentCalls, FieldGetCalls, FieldSetCalls;
        internal nint LastMethod, LastObject, LastSetPointer, LastVtableClass;
        internal nint[] LastArguments = [];
        internal bool LastSetWasStatic;
        internal int LastSetInteger;
        internal string? LastString;

        public nint DomainGet() { DomainCalls++; return Domain; }
        public nint ThreadCurrent() => ExistingThread;
        public nint ThreadAttach(nint domain) { AttachCalls++; return AttachedThread; }
        public void ThreadDetach(nint thread) { DetachCalls++; if (FailDetach) throw new InvalidOperationException("detach marker"); }
        public nint ObjectUnbox(nint obj) => Unboxed;
        public nint StringNew(nint domain, string value) { LastString = value; return 0x7777; }
        public nint RuntimeInvoke(nint method, nint obj, ReadOnlySpan<nint> arguments, out nint exception)
        { LastMethod = method; LastObject = obj; LastArguments = arguments.ToArray(); exception = Exception; return InvokeResult; }
        public string FormatException(nint exception) => FailFormatting ? throw new InvalidOperationException("formatting marker") : "fake target exception";
        public uint FieldGetFlags(nint field) => Flags;
        public int FieldSize(nint field) => StorageSize;
        public bool IsReferenceField(nint field) => ReferenceField;
        public nint FieldGetParent(nint field) { ParentCalls++; return 0x6000; }
        public nint ClassVtable(nint domain, nint klass) { LastVtableClass = klass; return 0x8000; }
        public void FieldGetValue(nint obj, nint field, nint storage) { FieldGetCalls++; *(int*)storage = FieldValue; }
        public void FieldSetValue(nint obj, nint field, nint value) => Set(value, false);
        public void FieldStaticGetValue(nint vtable, nint field, nint storage) { FieldGetCalls++; *(int*)storage = FieldValue; }
        public void FieldStaticSetValue(nint vtable, nint field, nint value) => Set(value, true);
        private void Set(nint pointer, bool isStatic)
        { FieldSetCalls++; LastSetPointer = pointer; LastSetWasStatic = isStatic; if (!ReferenceField) LastSetInteger = *(int*)pointer; }
    }
}
