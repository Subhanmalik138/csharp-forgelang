using ForgeLang.Core;

namespace ForgeLang.Cli;

/// <summary>
/// forgelang run &lt;file.fg&gt;   execute a program
/// forgelang repl              interactive session (globals persist)
/// forgelang check &lt;file.fg&gt; parse + analyze + compile, print warnings
/// forgelang disasm &lt;file.fg&gt; print bytecode listing
/// forgelang demo              run the built-in tour
/// Exit codes: 0 ok, 1 compile/runtime error, 2 usage error.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0) return Repl();
        try
        {
            switch (args[0])
            {
                case "run" when args.Length == 2:
                    new ForgeEngine().Run(File.ReadAllText(args[1]));
                    return 0;
                case "repl" when args.Length == 1:
                    return Repl();
                case "check" when args.Length == 2:
                    return Check(args[1]);
                case "disasm" when args.Length == 2:
                    Console.WriteLine(new ForgeEngine().Disassemble(File.ReadAllText(args[1])));
                    return 0;
                case "demo" when args.Length == 1:
                    new ForgeEngine().Run(DemoSource);
                    return 0;
                case "--help" or "-h" or "help":
                    PrintUsage();
                    return 0;
                case "--version" or "-v":
                    Console.WriteLine("forgelang 1.0.0");
                    return 0;
                default:
                    PrintUsage();
                    return 2;
            }
        }
        catch (ForgeCompileError error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        catch (ForgeRuntimeError error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        catch (IOException error)
        {
            Console.Error.WriteLine($"error: {error.Message}");
            return 1;
        }
    }

    private static int Check(string path)
    {
        var result = new ForgeEngine().Check(File.ReadAllText(path));
        foreach (var warning in result.Warnings) Console.WriteLine(warning);
        Console.WriteLine(
            $"ok: {result.Statements} top-level statement(s), " +
            $"{result.FoldedExpressions} constant expression(s) folded, " +
            $"{result.Warnings.Count} warning(s)");
        return 0;
    }

    private static int Repl()
    {
        var engine = new ForgeEngine();
        Console.WriteLine("ForgeLang REPL — type expressions or statements, Ctrl-D to exit.");
        var buffer = "";
        while (true)
        {
            Console.Write(buffer.Length == 0 ? "forge> " : "     .. ");
            var line = Console.ReadLine();
            if (line is null) { Console.WriteLine(); return 0; }
            buffer = buffer.Length == 0 ? line : buffer + "\n" + line;
            if (!IsComplete(buffer)) continue;
            var source = buffer.Trim();
            buffer = "";
            if (source.Length == 0) continue;
            try
            {
                // A bare expression echoes its value; statements run as-is.
                if (LooksLikeExpression(source))
                {
                    try { engine.Run($"print(({source}));"); continue; }
                    catch (ForgeCompileError) { /* fall through to plain run */ }
                }
                engine.Run(source.EndsWith(';') || source.EndsWith('}') ? source : source + ";");
            }
            catch (Exception error) when (error is ForgeCompileError or ForgeRuntimeError)
            {
                Console.Error.WriteLine(error);
            }
        }
    }

    private static bool LooksLikeExpression(string source) =>
        !source.StartsWith("let ") && !source.StartsWith("fn ") &&
        !source.StartsWith("if") && !source.StartsWith("while") &&
        !source.StartsWith("for") && !source.StartsWith("return") &&
        !source.Contains(';');

    /// <summary>Complete when braces/parens/brackets balance outside strings.</summary>
    private static bool IsComplete(string source)
    {
        var depth = 0;
        var inString = false;
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            if (inString)
            {
                if (c == '\\') i++;
                else if (c == '"') inString = false;
            }
            else if (c == '"') inString = true;
            else if (c is '(' or '{' or '[') depth++;
            else if (c is ')' or '}' or ']') depth--;
        }
        return depth <= 0 && !inString;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            forgelang — a small language with a bytecode compiler and VM

            usage:
              forgelang run <file.fg>    execute a program
              forgelang repl             interactive session (default)
              forgelang check <file.fg>  parse, analyze, compile; print warnings
              forgelang disasm <file.fg> print the bytecode listing
              forgelang demo             run the built-in tour
              forgelang --help           this text
              forgelang --version        version
            """);
    }

    private const string DemoSource = """
        // ForgeLang tour: closures, recursion, arrays, maps, interpolation.
        fn makeCounter(start) {
          let count = start;
          return fn() { count += 1; return count; };
        }
        let next = makeCounter(41);
        print("counter:", next(), next(), next());

        fn fib(n) { return n < 2 ? n : fib(n - 1) + fib(n - 2); }
        print("fib(15) =", fib(15));

        fn map(xs, f) {
          let out = [];
          for (let i = 0; i < len(xs); i += 1) push(out, f(xs[i]));
          return out;
        }
        let squares = map([1, 2, 3, 4, 5], fn(x) { return x * x; });
        print("squares:", squares);

        let person = {name: "Ada", role: "engineer", years: 7};
        print("${person["name"]} has ${person["years"]} years as an ${person["role"]}");
        print("keys:", keys(person), "has role:", has(person, "role"));

        let total = 0;
        for (let i = 1; i <= 100; i += 1) {
          if (i % 15 == 0) continue;
          total += i;
        }
        print("sum 1..100 skipping multiples of 15:", total);
        """;
}
