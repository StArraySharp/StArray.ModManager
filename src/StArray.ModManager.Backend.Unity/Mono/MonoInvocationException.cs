namespace StArray.ModManager.Mono;

/// <summary>A target-runtime exception captured by mono_runtime_invoke.</summary>
public sealed class MonoInvocationException : Exception
{
    /// <summary>Diagnostic address only; it is not a rooted, reusable Mono object reference.</summary>
    public nint NativeException { get; }

    private MonoInvocationException(nint exception, string message) : base(message)
        => NativeException = exception;

    internal static MonoInvocationException Create(nint exception, nint method)
    {
        string detail;
        try { detail = MonoRuntimeApi.Current.FormatException(exception); }
        catch (Exception formattingError) { detail = $"Exception formatting failed: {formattingError.Message}"; }
        return new(exception, $"Mono method 0x{method:X} threw: {detail}");
    }
}
