namespace ForgeLang.Core;

/// <summary>A lexing, parsing, or compile-time error with a source line.</summary>
public sealed class ForgeCompileError : Exception
{
    public int Line { get; }
    public string Phase { get; }

    public ForgeCompileError(string phase, int line, string message) : base(message)
    {
        Phase = phase;
        Line = line;
    }

    public override string ToString() => $"[line {Line}] {Phase} error: {Message}";
}

/// <summary>A runtime error, carrying a Forge-level stack trace when available.</summary>
public sealed class ForgeRuntimeError : Exception
{
    public int Line { get; set; }
    public List<string> Trace { get; } = new();

    public ForgeRuntimeError(string message, int line = 0) : base(message) => Line = line;

    public override string ToString()
    {
        var head = Line > 0 ? $"[line {Line}] runtime error: {Message}" : $"runtime error: {Message}";
        return Trace.Count == 0 ? head : head + "\n" + string.Join("\n", Trace.Select(t => "  " + t));
    }
}
