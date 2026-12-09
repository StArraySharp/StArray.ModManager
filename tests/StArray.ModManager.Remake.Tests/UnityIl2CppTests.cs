using System.Runtime.InteropServices;
using StArray.ModManager.Il2Cpp;

namespace StArray.ModManager.Remake.Tests;

[TestFixture, NonParallelizable]
public sealed class UnityIl2CppTests
{
    [Test]
    public void DomainIsCachedAndNestedScopesOnlyDetachTheirOwnedAttachment()
    {
        var api = new FakeApi();
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        var first = Il2CppDomain.Current!;
        var second = Il2CppDomain.Current!;
        Assert.That(first, Is.SameAs(second));
        first.ThreadAttach();
        second.ThreadAttach();
        first.ThreadDetach();
        Assert.That(api.DetachCalls, Is.Zero);
        second.ThreadDetach();
        Assert.Multiple(() =>
        {
            Assert.That(api.DomainCalls, Is.EqualTo(1));
            Assert.That(api.AttachCalls, Is.EqualTo(1));
            Assert.That(api.DetachCalls, Is.EqualTo(1));
            Assert.That(api.ActiveAttachments, Is.Zero);
        });
    }

    [Test]
    public void AGameOwnedThreadIsNeverDetachedByTheAdapter()
    {
        var api = new FakeApi { ExistingThread = 0x8000 };
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        using (Il2CppDomain.AttachCurrentThread())
        using (Il2CppDomain.AttachCurrentThread()) { }
        Assert.That(api.AttachCalls, Is.Zero);
        Assert.That(api.DetachCalls, Is.Zero);
    }

    [Test]
    public void DomainNotReadyIsRetriedInsteadOfCachingZero()
    {
        var api = new FakeApi { Domain = 0 };
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        Assert.That(Il2CppDomain.Current, Is.Null);
        api.Domain = 0x777;
        Assert.That(Il2CppDomain.Current!.Ptr, Is.EqualTo((nint)0x777));
        Assert.That(api.DomainCalls, Is.EqualTo(2));
    }

    [Test]
    public void RejectedAttachmentDoesNotLeaveNestingStateBehind()
    {
        var api = new FakeApi { AttachResult = 0 };
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        var domain = Il2CppDomain.Current!;
        Assert.Throws<InvalidOperationException>(domain.ThreadAttach);
        api.AttachResult = 0x200;
        domain.ThreadAttach();
        domain.ThreadDetach();
        Assert.That(api.AttachCalls, Is.EqualTo(2));
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public void FailedNativeDetachRetainsOwnershipForRetry()
    {
        var api = new FakeApi { FailDetach = true };
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        var domain = Il2CppDomain.Current!;
        domain.ThreadAttach();
        Assert.Throws<InvalidOperationException>(domain.ThreadDetach);
        Assert.That(api.ActiveAttachments, Is.EqualTo(1));
        api.FailDetach = false;
        domain.ThreadDetach();
        domain.ThreadDetach();
        Assert.That(api.DetachCalls, Is.EqualTo(2));
        Assert.That(api.ActiveAttachments, Is.Zero);
    }

    [Test]
    public void AForeignDomainCannotConsumeAnotherDomainsScope()
    {
        var api = new FakeApi();
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        var domain = Il2CppDomain.Current!;
        var foreign = new Il2CppDomain(0x999);
        domain.ThreadAttach();
        try
        {
            Assert.Throws<InvalidOperationException>(foreign.ThreadAttach);
            Assert.Throws<InvalidOperationException>(foreign.ThreadDetach);
            Assert.That(api.DetachCalls, Is.Zero);
        }
        finally { domain.ThreadDetach(); }
    }

    [Test]
    public void AttachmentScopeRejectsDisposalFromAnotherThreadAndRemainsUsable()
    {
        var api = new FakeApi();
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        var scope = Il2CppDomain.AttachCurrentThread();
        try
        {
            Exception? observed = null;
            var thread = new Thread(() =>
            {
                try { scope.Dispose(); } catch (Exception error) { observed = error; }
            });
            thread.Start();
            Assert.That(thread.Join(TimeSpan.FromSeconds(5)), Is.True);
            Assert.That(observed, Is.TypeOf<InvalidOperationException>());
            Assert.That(api.DetachCalls, Is.Zero);
        }
        finally { scope.Dispose(); }
        scope.Dispose();
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public void InvokeFormatsNativeFailureBeforeFinallyDetaching()
    {
        var api = new FakeApi { InvokeException = 0x6000 };
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        var method = new Il2CppMethod(0x7000);
        var error = Assert.Throws<Il2CppInvocationException>(() => method.Invoke(0x8000, [0x111, 0x222]));
        Assert.Multiple(() =>
        {
            Assert.That(error!.NativeException, Is.EqualTo((nint)0x6000));
            Assert.That(error.Message, Does.Contain("native failure"));
            Assert.That(error.NativeStackTrace, Is.EqualTo("at Game.Run()"));
            Assert.That(error.ToString(), Does.Contain("at Game.Run()"));
            Assert.That(api.LastMethod, Is.EqualTo((nint)0x7000));
            Assert.That(api.LastObject, Is.EqualTo((nint)0x8000));
            Assert.That(api.LastArguments, Is.EqualTo(new nint[] { 0x111, 0x222 }));
            Assert.That(api.FormatCalls, Is.EqualTo(2));
            Assert.That(api.AttachCalls, Is.EqualTo(1));
            Assert.That(api.DetachCalls, Is.EqualTo(1));
        });
    }

    [Test]
    public void AManagedInvokeFailureStillReleasesItsThreadAttachment()
    {
        var api = new FakeApi { FailInvoke = true };
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        Assert.Throws<InvalidOperationException>(() => new Il2CppMethod(0x7000).InvokeStatic());
        Assert.That(api.AttachCalls, Is.EqualTo(1));
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public unsafe void InvokeUnboxReadsTheReturnValueWhileTheThreadRemainsAttached()
    {
        int* storage = (int*)NativeMemory.Alloc((nuint)sizeof(int));
        try
        {
            *storage = 123456;
            var api = new FakeApi { InvokeResult = 0x456, UnboxedObject = (nint)storage };
            using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
            int result = new Il2CppMethod(0x7000).InvokeStaticUnbox<int>();
            Assert.That(result, Is.EqualTo(123456));
            Assert.That(api.UnboxCalls, Is.EqualTo(1));
            Assert.That(api.AttachCalls, Is.EqualTo(1));
            Assert.That(api.DetachCalls, Is.EqualTo(1));
        }
        finally { NativeMemory.Free(storage); }
    }

    [Test]
    public void VoidInvokeDoesNotAttemptToUnboxANullResult()
    {
        var api = new FakeApi();
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        Assert.That(new Il2CppMethod(0x7000).InvokeStaticUnbox<int>(), Is.Zero);
        Assert.That(api.UnboxCalls, Is.Zero);
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public void ExceptionFormattingFailureKeepsTheOriginalNativeExceptionIdentity()
    {
        var api = new FakeApi { InvokeException = 0x6000, FailFormat = true };
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        var error = Assert.Throws<Il2CppInvocationException>(() => new Il2CppMethod(0x7000).InvokeStatic());
        Assert.That(error!.NativeException, Is.EqualTo((nint)0x6000));
        Assert.That(error.Message, Does.Contain("native exception 0x6000"));
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public void ReferenceInstanceFieldUsesTheTargetsWriteBarrierAwareApi()
    {
        var api = new FakeApi { ReferenceField = true };
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        new Il2CppField(0x3000).SetValue(0x4000, (nint)0x5000);
        Assert.Multiple(() =>
        {
            Assert.That(api.ObjectFieldWrites, Is.EqualTo(1));
            Assert.That(api.ValueFieldWrites, Is.Zero);
            Assert.That(api.LastObject, Is.EqualTo((nint)0x4000));
            Assert.That(api.LastField, Is.EqualTo((nint)0x3000));
            Assert.That(api.LastReference, Is.EqualTo((nint)0x5000));
            Assert.That(api.DetachCalls, Is.EqualTo(1));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ReferenceFieldsRejectValuesSmallerThanATargetObjectPointer(bool isStatic)
    {
        var api = new FakeApi { ReferenceField = true, StaticField = isStatic };
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        Assert.Throws<ArgumentException>(() => new Il2CppField(0x3000).SetValue(0x4000, (byte)1));
        Assert.That(api.ObjectFieldWrites + api.ValueFieldWrites, Is.Zero);
        Assert.That(api.DetachCalls, Is.EqualTo(1));
    }

    [Test]
    public void StaticReferencesUseTheStaticFieldSetter()
    {
        var api = new FakeApi { ReferenceField = true, StaticField = true };
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        new Il2CppField(0x3000).SetValue(0, (nint)0x5000);
        Assert.That(api.ObjectFieldWrites, Is.Zero);
        Assert.That(api.ValueFieldWrites, Is.EqualTo(1));
        Assert.That(api.LastStatic, Is.True);
    }

    [Test]
    public void ValueFieldAccessUsesFieldMetadataRatherThanRawObjectOffsets()
    {
        var api = new FakeApi();
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        var field = new Il2CppField(0x3000);
        field.SetValue(0x4000, 123);
        Assert.That(field.GetValue<int>(0x4000), Is.EqualTo(42));
        Assert.That(api.ValueFieldWrites, Is.EqualTo(1));
        Assert.That(api.LastField, Is.EqualTo((nint)0x3000));
        Assert.That(api.LastObject, Is.EqualTo((nint)0x4000));
        Assert.That(api.AttachCalls, Is.EqualTo(2));
        Assert.That(api.DetachCalls, Is.EqualTo(2));
    }

    [Test]
    public void FieldStorageSizeIsValidatedBeforeNativeReadsOrWrites()
    {
        var api = new FakeApi();
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        var field = new Il2CppField(0x3000);
        Assert.Throws<ArgumentException>(() => field.GetValue<long>(0x4000));
        Assert.Throws<ArgumentException>(() => field.SetValue(0x4000, (byte)1));
        Assert.That(api.ValueFieldReads, Is.Zero);
        Assert.That(api.ValueFieldWrites, Is.Zero);
        Assert.Throws<ArgumentNullException>(() => field.GetValue<int>(0));
    }

    [TestCase(0x0e, true)]
    [TestCase(0x12, true)]
    [TestCase(0x14, true)]
    [TestCase(0x1c, true)]
    [TestCase(0x1d, true)]
    [TestCase(0x0f, false)]
    [TestCase(0x11, false)]
    public void FieldTypeClassificationDoesNotConfusePointersWithManagedReferences(int type, bool expected) =>
        Assert.That(NativeIl2CppRuntimeApi.IsDirectReferenceType(type), Is.EqualTo(expected));

    [Test]
    public void InvalidArrayLengthsAreRejectedBeforeEnteringNativeCode()
    {
        var api = new FakeApi();
        using var runtime = Il2CppRuntimeApi.OverrideForTesting(api);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Il2CppDomain(0x100).NewArray(0x200, -1));
        Assert.That(api.AttachCalls, Is.Zero);
    }

    [Test]
    public void UnsupportedGenericConstructionIsReportedInsteadOfPretendingANameLookupInstantiatesIt() =>
        Assert.Throws<NotSupportedException>(() => Il2CppClass.GetGeneric("System.Collections.Generic.List`1", "System.Int32"));

    private sealed class FakeApi : IIl2CppRuntimeApi
    {
        public nint Domain = 0x100, ExistingThread, AttachResult = 0x200, InvokeResult, InvokeException, UnboxedObject;
        public bool ReferenceField, StaticField, FailDetach, FailInvoke, FailFormat;
        public int DomainCalls, AttachCalls, DetachCalls, ActiveAttachments, ObjectFieldWrites, ValueFieldReads, ValueFieldWrites, UnboxCalls, FormatCalls;
        public nint LastObject, LastMethod, LastField, LastReference;
        public nint[] LastArguments = [];
        public bool LastStatic;
        public nint DomainGet() { DomainCalls++; return Domain; }
        public nint ThreadCurrent() => ExistingThread;
        public nint ThreadAttach(nint domain) { AttachCalls++; if (AttachResult != 0) ActiveAttachments++; return AttachResult; }
        public void ThreadDetach(nint thread)
        {
            DetachCalls++;
            if (FailDetach) throw new InvalidOperationException("detach marker");
            ActiveAttachments--;
        }
        private void RequireAttachment() => Assert.That(ActiveAttachments > 0 || ExistingThread != 0, Is.True, "The wrapper must enter the target runtime before native operations.");
        public nint ObjectUnbox(nint obj) { RequireAttachment(); UnboxCalls++; return UnboxedObject; }
        public int FieldGetFlags(nint field) { RequireAttachment(); return StaticField ? 0x10 : 0; }
        public int FieldSize(nint field) { RequireAttachment(); return ReferenceField ? nint.Size : sizeof(int); }
        public bool IsReferenceField(nint field) { RequireAttachment(); return ReferenceField; }
        public unsafe T GetFieldValue<T>(nint obj, nint field, bool isStatic) where T : unmanaged
        {
            RequireAttachment(); ValueFieldReads++; LastObject = obj; LastField = field;
            T value = default;
            if (typeof(T) == typeof(int)) *(int*)&value = 42;
            return value;
        }
        public void SetFieldValue<T>(nint obj, nint field, bool isStatic, T value) where T : unmanaged
        { RequireAttachment(); ValueFieldWrites++; LastObject = obj; LastField = field; LastStatic = isStatic; }
        public void SetObjectFieldValue(nint obj, nint field, nint value)
        { RequireAttachment(); ObjectFieldWrites++; LastObject = obj; LastField = field; LastReference = value; }
        public nint RuntimeInvoke(nint method, nint obj, ReadOnlySpan<nint> args, out nint exception)
        {
            RequireAttachment(); LastMethod = method; LastObject = obj; LastArguments = args.ToArray();
            if (FailInvoke) throw new InvalidOperationException("invoke marker");
            exception = InvokeException;
            return InvokeResult;
        }
        public string FormatException(nint exception)
        { RequireAttachment(); FormatCalls++; if (FailFormat) throw new InvalidOperationException(); return "native failure"; }
        public string FormatStackTrace(nint exception)
        { RequireAttachment(); FormatCalls++; if (FailFormat) throw new InvalidOperationException(); return "at Game.Run()"; }
    }
}
