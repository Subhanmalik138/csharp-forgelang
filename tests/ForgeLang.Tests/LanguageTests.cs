using ForgeLang.Core;

namespace ForgeLang.Tests;

public class LanguageTests
{
    private static string Run(string source) => ForgeEngine.RunToString(source).Trim();
    private static string Print(string expression) => Run($"print({expression});");

    [Theory]
    [InlineData("1 + 2 * 3", "7")]
    [InlineData("(1 + 2) * 3", "9")]
    [InlineData("10 / 4", "2.5")]
    [InlineData("10 % 3", "1")]
    [InlineData("-2 * -3", "6")]
    [InlineData("1 < 2 == true", "true")]
    [InlineData("3 >= 3 && 2 <= 1", "false")]
    [InlineData("!nil", "true")]
    [InlineData("!0", "false")] // 0 is truthy by design
    [InlineData("nil == nil", "true")]
    [InlineData("1 == \"1\"", "false")]
    [InlineData("true ? \"yes\" : \"no\"", "yes")]
    [InlineData("nil ? 1 : 2", "2")]
    public void Expressions(string expression, string expected) =>
        Assert.Equal(expected, Print(expression));

    [Fact]
    public void StringConcatAndInterpolation()
    {
        Assert.Equal("hello world", Print("\"hello \" + \"world\""));
        Assert.Equal("n=42", Run("let n = 40 + 2; print(\"n=${n}\");"));
        Assert.Equal("sum 3", Print("\"sum ${1 + 2}\""));
        Assert.Equal("x=[1, 2]", Run("let a = [1, 2]; print(\"x=${a}\");"));
        Assert.Equal("a\tb", Print("\"a\\tb\""));
    }

    [Fact]
    public void VariablesScopesAndAssignment()
    {
        var output = Run("""
            let x = 1;
            { let x = 2; print(x); }
            print(x);
            x += 10;
            x *= 2;
            print(x);
            let a = 1; let b = 2;
            a = b = 5;
            print(a, b);
            """);
        Assert.Equal("2\n1\n22\n5 5", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void ControlFlow()
    {
        var output = Run("""
            let total = 0;
            for (let i = 1; i <= 10; i += 1) {
              if (i == 3) continue;
              if (i == 8) break;
              total += i;
            }
            print(total);
            let n = 0;
            while (n < 3) n += 1;
            print(n);
            print(1 > 2 ? "a" : 2 > 1 ? "b" : "c");
            """);
        Assert.Equal("25\n3\nb", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void BreakInsideNestedBlocksPopsLocals()
    {
        // Regression: break must pop block locals and the loop condition.
        var output = Run("""
            let hits = 0;
            for (let i = 0; i < 10; i += 1) {
              { let inner = i * 2; if (inner > 4) break; hits += 1; }
            }
            print(hits);
            let j = 0;
            while (true) { let t = j; j += 1; if (j >= 3) break; }
            print(j);
            """);
        Assert.Equal("3\n3", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void FunctionsRecursionAndClosures()
    {
        var output = Run("""
            fn fib(n) { return n < 2 ? n : fib(n - 1) + fib(n - 2); }
            print(fib(15));
            fn makeCounter(start) {
              let count = start;
              return fn() { count += 1; return count; };
            }
            let a = makeCounter(0);
            let b = makeCounter(100);
            print(a(), a(), b());
            let apply = fn(f, x) { return f(x); };
            print(apply(fn(v) { return v * v; }, 9));
            """);
        Assert.Equal("610\n1 2 101\n81", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void ClosuresCaptureLoopBindings()
    {
        var output = Run("""
            let fns = [];
            for (let i = 0; i < 3; i += 1) {
              let offset = i * 10;
              push(fns, fn() { return offset; });
            }
            print(fns[0](), fns[1](), fns[2]());
            """);
        Assert.Equal("0 10 20", output);
    }

    [Fact]
    public void NestedUpvalues()
    {
        var output = Run("""
            fn outer() {
              let x = 1;
              fn middle() {
                fn inner() { x += 10; return x; }
                return inner;
              }
              return middle();
            }
            let f = outer();
            print(f(), f());
            """);
        Assert.Equal("11 21", output);
    }

    [Fact]
    public void ArraysAndMaps()
    {
        var output = Run("""
            let xs = [3, 1, 2];
            push(xs, 4);
            print(len(xs), xs[0], xs[-1], pop(xs), xs);
            xs[1] += 10;
            print(xs);
            print([1, 2] + [3]);
            let m = {name: "Ada", "years": 7};
            m["role"] = "engineer";
            print(m["name"], m["missing"], has(m, "role"), keys(m));
            print("forge"[0], "forge"[-1]);
            """);
        Assert.Equal(
            "4 3 4 4 [3, 1, 2]\n[3, 11, 2]\n[1, 2, 3]\nAda nil true [\"name\", \"role\", \"years\"]\nf e",
            output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void LogicalOperatorsShortCircuit()
    {
        var output = Run("""
            let calls = 0;
            fn side() { calls += 1; return true; }
            print(false && side(), true || side(), calls);
            print(nil || "fallback", 0 && "zero is truthy");
            """);
        Assert.Equal("false true 0\nfallback zero is truthy", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void Natives()
    {
        Assert.Equal("3", Print("len(\"abc\")"));
        Assert.Equal("number", Print("type(1.5)"));
        Assert.Equal("42", Print("num(\"42\")"));
        Assert.Equal("3", Print("floor(3.7)"));
        Assert.Equal("8", Print("pow(2, 3)"));
        Assert.Equal("1 9", Run("print(min(3, 1, 2), max(3, 9, 2));"));
    }

    [Fact]
    public void GlobalsPersistAcrossRuns()
    {
        var writer = new StringWriter();
        var engine = new ForgeEngine { Output = writer };
        engine.Run("let x = 20;");
        engine.Run("print(x + 22);");
        Assert.Equal("42", writer.ToString().Trim());
    }

    [Theory]
    [InlineData("print(nope);", "undefined variable 'nope'")]
    [InlineData("let x = 1; x();", "can only call functions")]
    [InlineData("fn f(a) { return a; } f();", "expects 1 argument")]
    [InlineData("print(1 / 0);", "division by zero")]
    [InlineData("let a = [1]; print(a[5]);", "out of range")]
    [InlineData("print(1 + true);", "operands of '+'")]
    [InlineData("let m = {}; print(m[1]);", "map index must be a string")]
    [InlineData("assert(1 == 2, \"math broke\");", "math broke")]
    public void RuntimeErrors(string source, string message)
    {
        var error = Assert.Throws<ForgeRuntimeError>(() => Run(source));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void RuntimeErrorCarriesStackTrace()
    {
        var error = Assert.Throws<ForgeRuntimeError>(() => Run("""
            fn inner() { return missing + 1; }
            fn outer() { return inner(); }
            outer();
            """));
        Assert.Contains(error.Trace, line => line.Contains("inner"));
        Assert.Contains(error.Trace, line => line.Contains("outer"));
    }

    [Theory]
    [InlineData("let x = ;")]
    [InlineData("break;")]
    [InlineData("return 1;")]
    [InlineData("let x = x; { let y = y; }")]
    [InlineData("{ let a = 1; let a = 2; }")]
    [InlineData("print(\"unterminated);")]
    [InlineData("fn f(a, a) { return a; }")]
    public void CompileErrors(string source) =>
        Assert.Throws<ForgeCompileError>(() => Run(source));

    [Fact]
    public void LexerHandlesCommentsAndNumbers()
    {
        var tokens = new Lexer("// note\nlet x = 1.5e2; /* block\ncomment */").ScanAll();
        Assert.Contains(tokens, t => t.Type == TokenType.Number && (double)t.Literal! == 150.0);
        Assert.Equal(TokenType.Eof, tokens[^1].Type);
    }

    [Fact]
    public void OptimizerFoldsConstantsButNotFailures()
    {
        var result = new ForgeEngine().Check("print(1 + 2 * 3); print(\"a\" + \"b\");");
        Assert.True(result.FoldedExpressions >= 2);
        // Division by zero must stay a runtime error, not a compile-time crash.
        Assert.Throws<ForgeRuntimeError>(() => Run("print(1 / 0);"));
        var disasm = new ForgeEngine().Disassemble("print(1 + 2);");
        Assert.Contains("'3'", disasm);
        Assert.DoesNotContain("Add", disasm);
    }

    [Fact]
    public void AnalyzerWarnsOnUnusedAndUnreachable()
    {
        var result = new ForgeEngine().Check("""
            fn f() {
              let unused = 1;
              return 2;
              print("dead");
            }
            print(f());
            """);
        Assert.Contains(result.Warnings, w => w.Message.Contains("never read"));
        Assert.Contains(result.Warnings, w => w.Message.Contains("unreachable"));
    }

    [Fact]
    public void AnalyzerCountsCapturedReadsAsUses()
    {
        var result = new ForgeEngine().Check("""
            fn make() {
              let count = 0;
              return fn() { count += 1; return count; };
            }
            print(make()());
            """);
        Assert.DoesNotContain(result.Warnings, w => w.Message.Contains("count"));
    }

    [Fact]
    public void DisassemblerShowsNestedFunctionsAndJumps()
    {
        var disasm = new ForgeEngine().Disassemble("""
            fn greet(name) { return "hi ${name}"; }
            for (let i = 0; i < 3; i += 1) print(greet("ada"));
            """);
        Assert.Contains("== greet", disasm);
        Assert.Contains("Closure", disasm);
        Assert.Contains("JumpIfFalse", disasm);
        Assert.Contains("Loop", disasm);
    }

    [Fact]
    public void DeepRecursionIsACleanError()
    {
        var error = Assert.Throws<ForgeRuntimeError>(() =>
            Run("fn boom(n) { return boom(n + 1); } boom(0);"));
        Assert.Contains("overflow", error.Message);
    }
}
