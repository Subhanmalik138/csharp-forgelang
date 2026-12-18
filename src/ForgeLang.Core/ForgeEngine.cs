namespace ForgeLang.Core;

/// <summary>Facade tying the pipeline together: parse, analyze, optimize, compile, run.</summary>
public sealed class ForgeEngine
{
    private readonly Vm _vm = new();

    public TextWriter Output
    {
        get => _vm.Output;
        set => _vm.Output = value;
    }

    public sealed record CheckResult(
        int Statements, int FoldedExpressions, List<AnalysisWarning> Warnings);

    /// <summary>Parses and compiles without running. Throws ForgeCompileError on bad code.</summary>
    public CompiledFunction Compile(string source)
    {
        var program = Parser.ParseProgram(source);
        Optimizer.Fold(program);
        return Compiler.CompileScript(program);
    }

    /// <summary>Runs source in this engine's VM (globals persist between calls).</summary>
    public void Run(string source) => _vm.Interpret(Compile(source));

    public CheckResult Check(string source)
    {
        var program = Parser.ParseProgram(source);
        var warnings = Analyzer.Analyze(program);
        var folded = Optimizer.Fold(program);
        Compiler.CompileScript(program); // surface compile errors too
        return new CheckResult(program.Count, folded, warnings);
    }

    public string Disassemble(string source) => Disassembler.Disassemble(Compile(source));

    /// <summary>One-shot helper: run source, return everything print() wrote.</summary>
    public static string RunToString(string source)
    {
        var writer = new StringWriter();
        new ForgeEngine { Output = writer }.Run(source);
        return writer.ToString();
    }
}
