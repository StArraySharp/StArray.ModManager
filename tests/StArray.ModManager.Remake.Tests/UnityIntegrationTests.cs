using System.Runtime.InteropServices;
using StArray.ModManager.Backend.Common.Native;
using StArray.ModManager.Backend.Unity;
using StArray.ModManager.Backend.Unity.Interop;
using StArray.ModManager.Backend.Unity.Scheduling;
using StArray.ModManager.RuntimeAbstractions;
using StArray.ModManager.UnityEngine;
using StArray.ModManager.Windows.Bootstrap;
using StArray.ModManager.Il2Cpp;

namespace StArray.ModManager.Remake.Tests;

[TestFixture, NonParallelizable]
public sealed class UnityIntegrationTests
{
    [Test]
    public void CoreholdCanExplicitlySelectUnityAndItsGcHandleAbi()
    {
        var options = CoreholdOptions.Parse(["--unity", "--unity-gchandles", "pointer"], TestContext.CurrentContext.TestDirectory);
        Assert.That(options.UseUnity, Is.True);
        Assert.That(options.UnityGcHandleAbi, Is.EqualTo(Il2CppGcHandleAbi.PointerSized));
        Assert.Throws<ArgumentException>(() => CoreholdOptions.Parse(["--unity-gchandles", "pointer"], TestContext.CurrentContext.TestDirectory));
        Assert.Throws<ArgumentException>(() => CoreholdOptions.Parse(["--unity", "--unity-gchandles", "invalid"], TestContext.CurrentContext.TestDirectory));
    }

    [Test]
    public void ValueLayoutsMatchUnityFieldOrder()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Marshal.SizeOf<Vector2>(), Is.EqualTo(8));
            Assert.That(Marshal.SizeOf<Vector3>(), Is.EqualTo(12));
            Assert.That(Marshal.SizeOf<Vector4>(), Is.EqualTo(16));
            Assert.That(Marshal.SizeOf<Quaternion>(), Is.EqualTo(16));
            Assert.That(Marshal.SizeOf<Color>(), Is.EqualTo(16));
            Assert.That(Marshal.SizeOf<Rect>(), Is.EqualTo(16));
            Assert.That(Marshal.SizeOf<Bounds>(), Is.EqualTo(24));
            Assert.That(Marshal.SizeOf<Matrix4x4>(), Is.EqualTo(64));
            Assert.That((int)Marshal.OffsetOf<Matrix4x4>(nameof(Matrix4x4.m30)), Is.EqualTo(12));
            Assert.That((int)Marshal.OffsetOf<Matrix4x4>(nameof(Matrix4x4.m01)), Is.EqualTo(16));
            Assert.That((int)Marshal.OffsetOf<Bounds>(nameof(Bounds.extents)), Is.EqualTo(12));
        });
    }

    [Test]
    public void SchedulerUsesBoundThreadAndDefersNewWorkUntilTheNextFrame()
    {
        using var scheduler = new UnityMainThreadScheduler();
        var calls = new List<int>();
        var first = scheduler.InvokeAsync(() =>
        {
            calls.Add(1);
            _ = scheduler.InvokeAsync(() => calls.Add(3));
        });
        var second = scheduler.InvokeAsync(() => calls.Add(2));
        Assert.That(first.IsCompleted, Is.False);
        Assert.Throws<InvalidOperationException>(() => scheduler.Pump());
        scheduler.BindCurrentThread();
        Assert.That(scheduler.Pump(), Is.EqualTo(2));
        Assert.That(first.IsCompletedSuccessfully && second.IsCompletedSuccessfully, Is.True);
        Assert.That(calls, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(scheduler.Pump(), Is.EqualTo(1));
        Assert.That(calls, Is.EqualTo(new[] { 1, 2, 3 }));
    }

    [Test]
    public void SchedulerRejectsWrongThreadAndRecursivePumpsButContinuesOtherTasks()
    {
        using var scheduler = new UnityMainThreadScheduler();
        scheduler.BindCurrentThread();
        var other = Task.Factory.StartNew(() =>
        {
            Assert.Throws<InvalidOperationException>(scheduler.BindCurrentThread);
            Assert.Throws<InvalidOperationException>(() => scheduler.Pump());
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        other.GetAwaiter().GetResult();
        var recursive = scheduler.InvokeAsync(() => scheduler.Pump());
        int ran = 0;
        var success = scheduler.InvokeAsync(() => ran++);
        scheduler.Pump();
        Assert.That(recursive.Exception?.GetBaseException(), Is.TypeOf<InvalidOperationException>());
        Assert.That(success.IsCompletedSuccessfully && ran == 1, Is.True);
    }

    [Test]
    public void SchedulerCancelsPendingWorkAndQuiesceCanBeRetriedOutsideTheCallback()
    {
        var scheduler = new UnityMainThreadScheduler();
        scheduler.BindCurrentThread();
        using var cancel = new CancellationTokenSource();
        bool ran = false;
        var canceled = scheduler.InvokeAsync(() => ran = true, cancel.Token);
        cancel.Cancel();
        var selfStop = scheduler.InvokeAsync(scheduler.Quiesce);
        scheduler.Pump();
        Assert.That(ran, Is.False);
        Assert.That(canceled.IsCanceled, Is.True);
        Assert.That(selfStop.Exception?.GetBaseException(), Is.TypeOf<InvalidOperationException>());
        var pending = scheduler.InvokeAsync(() => ran = true);
        scheduler.Dispose();
        scheduler.Dispose();
        Assert.That(pending.IsCanceled, Is.True);
        Assert.That(ran, Is.False);
        Assert.Throws<ObjectDisposedException>(() => scheduler.InvokeAsync(() => { }));
    }

    [Test]
    public void SchedulerQuiesceWaitsForAnAlreadyRunningUpdate()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var scheduler = new UnityMainThreadScheduler();
        var task = scheduler.InvokeAsync(() => { entered.Set(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException(); });
        var pumping = Task.Factory.StartNew(() => { scheduler.BindCurrentThread(); scheduler.Pump(); },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
        using var stopping = new ManualResetEventSlim();
        var stop = Task.Factory.StartNew(() => { stopping.Set(); scheduler.Quiesce(); },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            Assert.That(stopping.Wait(TimeSpan.FromSeconds(5)), Is.True);
            Assert.That(stop.Wait(TimeSpan.FromMilliseconds(75)), Is.False);
        }
        finally { release.Set(); }
        Task.WaitAll(pumping, stop);
        Assert.That(task.IsCompletedSuccessfully, Is.True);
    }

    [Test]
    public void LoadedModuleProbeDoesNotLoadMissingLibrariesAndValidatesRuntimeExports()
    {
        string name = "ModManager_missing_runtime_1aa39877.dll";
        Assert.That(LoadedNativeLibrary.TryAcquire(name, out _), Is.False);
        Assert.Throws<DllNotFoundException>(() => UnityNativeLibraries.Configure(RuntimeBackend.Mono, name));
        if (OperatingSystem.IsWindows())
        {
            Assert.That(LoadedNativeLibrary.TryAcquire("kernel32.dll", out var handle), Is.True);
            try { Assert.That(NativeLibrary.TryGetExport(handle, "GetModuleHandleW", out _), Is.True); }
            finally { LoadedNativeLibrary.Release(handle); }
            Assert.Throws<EntryPointNotFoundException>(() => UnityNativeLibraries.Configure(RuntimeBackend.Mono, "kernel32.dll"));
        }
    }

    [Test]
    public void MissingUnityEngineTimesOutWithoutHoldingTheSessionLease()
    {
        if (RuntimeManager.Detect() != RuntimeBackend.None) Assert.Ignore("This test expects a process without a loaded Unity engine.");
        for (int i = 0; i < 2; i++)
            Assert.That(async () => await UnityBackendSession.AttachAsync(new() { ReadyTimeout = TimeSpan.Zero }),
                Throws.TypeOf<TimeoutException>());
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.That(async () => await UnityBackendSession.AttachAsync(cancellationToken: canceled.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }
}
