using System.Runtime.InteropServices;
using System.Text;
using StArray.ModManager.Hosting;
using StArray.ModManager.Windows.Bootstrap;

namespace StArray.ModManager.Remake.Tests;

[TestFixture, NonParallelizable]
public sealed class CoreholdTests
{
    private static string DeploymentDirectory => Path.GetFullPath(Path.Combine(
        TestContext.CurrentContext.TestDirectory, "Corehold 测试 deployment", "managed"));

    private static CoreholdOptions Options(params string[] args) => CoreholdOptions.Parse(args, DeploymentDirectory);

    [Test]
    public void DefaultPathsAreAnchoredToDeploymentAndStartWithoutGraphics()
    {
        var options = Options();
        Assert.Multiple(() =>
        {
            Assert.That(options.BaseDirectory, Is.EqualTo(DeploymentDirectory));
            Assert.That(options.ModDirectories, Is.EqualTo(new[] { Path.GetFullPath("../mods", DeploymentDirectory) }));
            Assert.That(options.DataDirectory, Is.EqualTo(Path.GetFullPath("../data", DeploymentDirectory)));
            Assert.That(options.InstallDirectory, Is.EqualTo(Path.GetFullPath("../mods", DeploymentDirectory)));
            Assert.That(options.LogPath, Is.EqualTo(Path.GetFullPath("../logs/modmanager.log", DeploymentDirectory)));
            Assert.That(options.Graphics, Is.EqualTo(CoreholdGraphicsApi.None));
            Assert.That(options.PanelVisible, Is.True);
        });
    }

    [Test]
    public void LegacyPositionalModsAndAdditionalRootsResolveIndependentlyOfCurrentDirectory()
    {
        string external = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "external Mods"));
        var options = Options("../游戏 Mods", "--mods", external, "--mods", "../游戏 Mods",
            "--data", "../profile/data", "--install", "../profile/install", "--log", "../profile/logs/manager.log",
            "--graphics", "directx", "--hidden");
        Assert.Multiple(() =>
        {
            Assert.That(options.ModDirectories, Is.EqualTo(new[]
            {
                Path.GetFullPath("../游戏 Mods", DeploymentDirectory), external
            }));
            Assert.That(options.DataDirectory, Is.EqualTo(Path.GetFullPath("../profile/data", DeploymentDirectory)));
            Assert.That(options.InstallDirectory, Is.EqualTo(Path.GetFullPath("../profile/install", DeploymentDirectory)));
            Assert.That(options.LogPath, Is.EqualTo(Path.GetFullPath("../profile/logs/manager.log", DeploymentDirectory)));
            Assert.That(options.Graphics, Is.EqualTo(CoreholdGraphicsApi.Direct3D11 | CoreholdGraphicsApi.Direct3D12));
            Assert.That(options.PanelVisible, Is.False);
            Assert.That(options.ModDirectories.All(Path.IsPathFullyQualified), Is.True);
        });
    }

    [TestCase("none", CoreholdGraphicsApi.None)]
    [TestCase("gl", CoreholdGraphicsApi.OpenGL)]
    [TestCase("DX11", CoreholdGraphicsApi.Direct3D11)]
    [TestCase("dx12", CoreholdGraphicsApi.Direct3D12)]
    [TestCase("directx", CoreholdGraphicsApi.Direct3D11 | CoreholdGraphicsApi.Direct3D12)]
    [TestCase("all", CoreholdGraphicsApi.OpenGL | CoreholdGraphicsApi.Direct3D11 | CoreholdGraphicsApi.Direct3D12)]
    public void ExplicitGraphicsSelectionAndDisabledLoggingArePreserved(string graphics, CoreholdGraphicsApi expected)
    {
        var options = Options("--graphics", graphics, "--no-log");
        Assert.That(options.Graphics, Is.EqualTo(expected));
        Assert.That(options.LogPath, Is.Null);
    }

    private static IEnumerable<TestCaseData> InvalidOptions()
    {
        yield return new TestCaseData(new object[] { new[] { "--minhook", "obsolete.dll" } }).SetName("Corehold rejects removed native engine option");
        yield return new TestCaseData(new object[] { new[] { "--unknown" } }).SetName("Corehold rejects unknown options");
        yield return new TestCaseData(new object[] { new[] { "--graphics", "vk" } }).SetName("Corehold rejects unsupported graphics");
        yield return new TestCaseData(new object[] { new[] { "--data" } }).SetName("Corehold rejects missing option values");
        yield return new TestCaseData(new object[] { new[] { "--mods", " " } }).SetName("Corehold rejects blank Mod directory");
        yield return new TestCaseData(new object[] { new[] { "--hidden", "--hidden" } }).SetName("Corehold rejects duplicate flags");
        yield return new TestCaseData(new object[] { new[] { "--graphics", "gl", "--graphics", "dx11" } }).SetName("Corehold rejects conflicting graphics options");
        yield return new TestCaseData(new object[] { new[] { "--log", "log.txt", "--no-log" } }).SetName("Corehold rejects conflicting log options");
        yield return new TestCaseData(new object[] { new[] { "Mods", "second-positional-path" } }).SetName("Corehold rejects multiple positional paths");
        yield return new TestCaseData(new object[] { new[] { "--no-log", "late-positional-path" } }).SetName("Corehold requires positional path first");
        yield return new TestCaseData(new object[] { new string[] { null! } }).SetName("Corehold rejects null arguments");
    }

    [TestCaseSource(nameof(InvalidOptions))]
    public void InvalidDeploymentArgumentsAreRejected(string[] arguments) =>
        Assert.Throws<ArgumentException>(() => Options(arguments));

    [TestCase("--mods")]
    [TestCase("--data")]
    [TestCase("--install")]
    [TestCase("--log")]
    [TestCase("--graphics")]
    public void AnotherFlagCannotSilentlyBecomeAnOptionValue(string option) =>
        Assert.Throws<ArgumentException>(() => Options(option, "--hidden"));

    [Test]
    public void ExplicitRelativePathCanStillNameADirectoryThatBeginsWithDashes()
    {
        var options = Options("--mods", "./--hidden");
        Assert.That(options.ModDirectories, Is.EqualTo(new[] { Path.GetFullPath("./--hidden", DeploymentDirectory) }));
        Assert.That(options.PanelVisible, Is.True);
    }

    [Test]
    public void Utf8ArgumentsAreCopiedBeforeCoreholdReleasesItsMemory()
    {
        string[] expected = ["D:/游戏/模组 😀", "--graphics", "none", "--no-log", ""];
        string[] actual;
        using (var native = new NativeArguments(expected))
        {
            actual = CoreholdEntry.CopyArguments(expected.Length, native.Pointer);
            native.Poison();
        }
        Assert.That(actual, Is.EqualTo(expected));
        Assert.That(CoreholdEntry.CopyArguments(0, 0), Is.Empty);
    }

    [Test]
    public unsafe void InvalidNativeArgumentArraysReturnManagedValidationErrors()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CoreholdEntry.CopyArguments(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CoreholdEntry.CopyArguments(257, 0));
        Assert.Throws<ArgumentNullException>(() => CoreholdEntry.CopyArguments(1, 0));

        nint emptyArgument = 0;
        nint pointer = (nint)(&emptyArgument);
        Assert.Throws<ArgumentException>(() => CoreholdEntry.CopyArguments(1, pointer));

        byte* invalidUtf8 = stackalloc byte[2] { 0xff, 0 };
        nint invalid = (nint)invalidUtf8;
        nint invalidArray = (nint)(&invalid);
        Assert.Throws<DecoderFallbackException>(() => CoreholdEntry.CopyArguments(1, invalidArray));
    }

    [Test]
    public unsafe void UnboundedNativeStringsAreRejectedBeforeReadingPastTheArgumentLimit()
    {
        var text = (byte*)NativeMemory.Alloc(65_536);
        try
        {
            new Span<byte>(text, 65_536).Fill((byte)'x');
            nint argument = (nint)text;
            nint pointer = (nint)(&argument);
            Assert.Throws<ArgumentException>(() => CoreholdEntry.CopyArguments(1, pointer));
        }
        finally { NativeMemory.Free(text); }
    }

    [Test]
    public unsafe void NativeCdeclValidationAndLastErrorBoundaryDoNotStartTheProcessHost()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            Assert.Ignore("Corehold entry supports Windows x64; argument-copy/controller tests remain portable.");
        delegate* unmanaged[Cdecl]<int, nint, int> entry = &CoreholdEntry.Entry;
        delegate* unmanaged[Cdecl]<int> state = &CoreholdEntry.GetState;
        delegate* unmanaged[Cdecl]<nint, int, int> error = &CoreholdEntry.GetLastError;
        int previousState = state();
        Assert.That(entry(-1, 0), Is.EqualTo((int)CoreholdResult.InvalidArguments));
        Assert.That(state(), Is.EqualTo(previousState));
        int required = error(0, 0);
        Assert.That(required, Is.GreaterThan(1));
        var buffer = (byte*)NativeMemory.Alloc((nuint)required);
        try
        {
            new Span<byte>(buffer, required).Fill(0x7f);
            Assert.That(error((nint)buffer, required - 1), Is.EqualTo(required));
            Assert.That(buffer[0], Is.EqualTo(0x7f)); // Never return an unterminated truncated error.
            Assert.That(error((nint)buffer, required), Is.EqualTo(required));
            Assert.That(buffer[required - 1], Is.Zero);
            Assert.That(Marshal.PtrToStringUTF8((nint)buffer), Does.Contain("argc"));
            Assert.That(error(0, required), Is.EqualTo(-1));
            Assert.That(error((nint)buffer, -1), Is.EqualTo(-1));
        }
        finally { NativeMemory.Free(buffer); }
    }

    [Test]
    public void ResumeRequiresAnInitialDeploymentAndRepeatedStartDoesNotDuplicateResources()
    {
        int created = 0;
        var session = new FakeSession();
        var controller = new CoreholdController(_ => { created++; return session; });
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.NotStarted));
        Assert.That(controller.Shutdown(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Start(Options()), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Start(Options("--hidden")), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.Multiple(() =>
        {
            Assert.That(created, Is.EqualTo(1));
            Assert.That(session.StartCalls, Is.EqualTo(1));
            Assert.That(session.ResumeCalls, Is.Zero);
            Assert.That(controller.State, Is.EqualTo(CoreholdState.Running));
        });
    }

    [Test]
    public void ShutdownAndResumeUseTheExistingDeploymentAndAreIdempotent()
    {
        var session = new FakeSession();
        var controller = new CoreholdController(_ => session);
        Assert.That(controller.Start(Options()), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Shutdown(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Shutdown(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.State, Is.EqualTo(CoreholdState.Stopped));
        Assert.That(controller.Start(Options()), Is.EqualTo((int)CoreholdResult.Busy));
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.Multiple(() =>
        {
            Assert.That(session.StartCalls, Is.EqualTo(1));
            Assert.That(session.ShutdownCalls, Is.EqualTo(1));
            Assert.That(session.ResumeCalls, Is.EqualTo(1));
            Assert.That(controller.State, Is.EqualTo(CoreholdState.Running));
            Assert.That(controller.LastError, Is.Empty);
        });
    }

    [Test]
    public void ReentrantLifecycleCallsFromStartupAndShutdownAreRejectedInsteadOfWaitingOnThemselves()
    {
        CoreholdController? controller = null;
        var nested = new List<int>();
        void Reenter()
        {
            nested.Add(controller!.Start(Options()));
            nested.Add(controller.Shutdown());
            nested.Add(controller.Resume());
        }
        var session = new FakeSession { OnStart = Reenter, OnShutdown = Reenter, OnResume = Reenter };
        controller = new CoreholdController(_ => session);
        Assert.That(controller.Start(Options()), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Shutdown(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(nested, Has.Count.EqualTo(9));
        Assert.That(nested, Is.All.EqualTo((int)CoreholdResult.Busy));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CompetingLifecycleCallsReturnBusyWhileAnotherNativeCallerOwnsTheTransition(bool stopping)
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        void Block()
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test did not release its lifecycle operation.");
        }
        var session = new FakeSession();
        var controller = new CoreholdController(_ => session);
        if (stopping)
        {
            Assert.That(controller.Start(Options()), Is.EqualTo((int)CoreholdResult.Success));
            session.OnShutdown = Block;
        }
        else session.OnStart = Block;
        var owningCall = Task.Factory.StartNew(() => stopping ? controller.Shutdown() : controller.Start(Options()),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
            var competingCall = Task.Factory.StartNew(() => new[]
            {
                controller.Start(Options()), controller.Shutdown(), controller.Resume()
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Assert.That(competingCall.Wait(TimeSpan.FromSeconds(2)), Is.True, "Native lifecycle calls must not block a rendering callback.");
            Assert.That(competingCall.Result, Is.All.EqualTo((int)CoreholdResult.Busy));
        }
        finally { release.Set(); }
        Assert.That(owningCall.GetAwaiter().GetResult(), Is.EqualTo((int)CoreholdResult.Success));
    }

    [Test]
    public void StartupFailureUnwindsThePublishedSessionAndKeepsUsefulDiagnostics()
    {
        var session = new FakeSession { OnStart = () => throw new InvalidOperationException("startup marker") };
        var controller = new CoreholdController(_ => session);
        Assert.That(controller.Start(Options()), Is.EqualTo((int)CoreholdResult.StartupFailed));
        Assert.Multiple(() =>
        {
            Assert.That(session.ShutdownCalls, Is.EqualTo(1));
            Assert.That(controller.State, Is.EqualTo(CoreholdState.Faulted));
            Assert.That(controller.LastError, Does.Contain("startup marker"));
        });
        Assert.That(controller.Shutdown(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(session.ResumeCalls, Is.EqualTo(1));
        Assert.That(controller.LastError, Is.Empty);
    }

    [Test]
    public void FailureBeforeSessionPublicationCanBeStoppedAndRetriedWithANewDeployment()
    {
        bool fail = true;
        var session = new FakeSession();
        var controller = new CoreholdController(_ => fail
            ? throw new InvalidOperationException("factory marker") : session);
        Assert.That(controller.Start(Options()), Is.EqualTo((int)CoreholdResult.StartupFailed));
        Assert.That(controller.State, Is.EqualTo(CoreholdState.Faulted));
        Assert.That(controller.LastError, Does.Contain("factory marker"));
        Assert.That(controller.Shutdown(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.State, Is.EqualTo(CoreholdState.Stopped));
        Assert.That(controller.LastError, Is.Empty);
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.NotStarted));
        Assert.That(session.ShutdownCalls, Is.Zero);
        fail = false;
        Assert.That(controller.Start(Options("--hidden")), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.State, Is.EqualTo(CoreholdState.Running));
        Assert.That(session.StartCalls, Is.EqualTo(1));
    }

    [Test]
    public void FailedRollbackRetainsTheSessionUntilShutdownRetrySucceeds()
    {
        bool cannotRetire = true;
        int created = 0;
        var session = new FakeSession
        {
            OnStart = () => throw new InvalidOperationException("startup marker"),
            OnShutdown = () => { if (cannotRetire) throw new TimeoutException("GPU cleanup marker"); }
        };
        var controller = new CoreholdController(_ => { created++; return session; });
        Assert.That(controller.Start(Options()), Is.EqualTo((int)CoreholdResult.StartupFailed));
        Assert.That(controller.LastError, Does.Contain("startup marker").And.Contain("GPU cleanup marker"));
        Assert.That(controller.Shutdown(), Is.EqualTo((int)CoreholdResult.ShutdownFailed));
        Assert.That(controller.State, Is.EqualTo(CoreholdState.Faulted));
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.Busy));
        Assert.That(controller.Start(Options()), Is.EqualTo((int)CoreholdResult.Busy));
        Assert.That(created, Is.EqualTo(1));
        cannotRetire = false;
        Assert.That(controller.Shutdown(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.State, Is.EqualTo(CoreholdState.Stopped));
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.LastError, Is.Empty);
    }

    [Test]
    public void ResumeFailureRollsBackTheNewHostBeforeAllowingAnotherResume()
    {
        bool fail = true;
        var session = new FakeSession
        { OnResume = () => { if (fail) throw new InvalidOperationException("resume marker"); } };
        var controller = new CoreholdController(_ => session);
        Assert.That(controller.Start(Options()), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Shutdown(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.StartupFailed));
        Assert.That(session.ShutdownCalls, Is.EqualTo(2));
        Assert.That(controller.State, Is.EqualTo(CoreholdState.Faulted));
        Assert.That(controller.LastError, Does.Contain("resume marker"));
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.Busy));
        fail = false;
        Assert.That(controller.Shutdown(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.Resume(), Is.EqualTo((int)CoreholdResult.Success));
        Assert.That(controller.State, Is.EqualTo(CoreholdState.Running));
    }

    private sealed class FakeSession : ICoreholdSession
    {
        public ModManagerHost? Host => null;
        public int StartCalls, ShutdownCalls, ResumeCalls;
        public Action? OnStart, OnShutdown, OnResume;
        public void Start() { Interlocked.Increment(ref StartCalls); OnStart?.Invoke(); }
        public void Shutdown() { Interlocked.Increment(ref ShutdownCalls); OnShutdown?.Invoke(); }
        public void Resume() { Interlocked.Increment(ref ResumeCalls); OnResume?.Invoke(); }
    }

    private sealed class NativeArguments : IDisposable
    {
        private readonly List<(nint Pointer, int Bytes)> _strings = [];
        public nint Pointer { get; }
        public NativeArguments(string[] arguments)
        {
            Pointer = Marshal.AllocHGlobal(arguments.Length * IntPtr.Size);
            for (int i = 0; i < arguments.Length; i++)
            {
                var text = Marshal.StringToCoTaskMemUTF8(arguments[i]);
                _strings.Add((text, Encoding.UTF8.GetByteCount(arguments[i]) + 1));
                Marshal.WriteIntPtr(Pointer, i * IntPtr.Size, text);
            }
        }
        public void Poison()
        {
            foreach (var (pointer, bytes) in _strings)
                for (int i = 0; i < bytes; i++) Marshal.WriteByte(pointer, i, 0x7f);
        }
        public void Dispose()
        {
            foreach (var (pointer, _) in _strings) Marshal.FreeCoTaskMem(pointer);
            Marshal.FreeHGlobal(Pointer);
        }
    }
}
