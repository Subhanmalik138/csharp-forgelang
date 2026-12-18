namespace ForgeLang.Core;

public sealed record AnalysisWarning(int Line, string Message)
{
    public override string ToString() => $"[line {Line}] warning: {Message}";
}

/// <summary>
/// Static checks that do not stop compilation: unused local variables,
/// unreachable statements after return/break/continue, and shadowing.
/// Reads inside nested functions count as uses of captured variables.
/// Top-level (global) declarations are exempt from the unused check.
/// </summary>
public static class Analyzer
{
    private sealed class Variable
    {
        public required string Name;
        public required int Line;
        public bool Read;
        public bool IsParameter;
    }

    private sealed class Scope
    {
        public Dictionary<string, Variable> Variables = new();
        public Scope? Parent;
    }

    public static List<AnalysisWarning> Analyze(List<Stmt> program)
    {
        var warnings = new List<AnalysisWarning>();
        var global = new Scope();
        WalkList(program, global, warnings, isTopLevel: true);
        return warnings.OrderBy(w => w.Line).ToList();
    }

    private static void WalkList(List<Stmt> statements, Scope scope, List<AnalysisWarning> warnings, bool isTopLevel = false)
    {
        var terminated = false;
        foreach (var stmt in statements)
        {
            if (terminated)
            {
                warnings.Add(new AnalysisWarning(stmt.Line, "unreachable statement"));
                terminated = false; // warn once per run of dead code
            }
            WalkStmt(stmt, scope, warnings, isTopLevel);
            if (stmt is ReturnStmt or BreakStmt or ContinueStmt) terminated = true;
        }
    }

    private static void CloseScope(Scope scope, List<AnalysisWarning> warnings)
    {
        foreach (var variable in scope.Variables.Values)
            if (!variable.Read && !variable.IsParameter)
                warnings.Add(new AnalysisWarning(variable.Line, $"variable '{variable.Name}' is declared but never read"));
    }

    private static void Declare(Scope scope, string name, int line, List<AnalysisWarning> warnings, bool isParameter = false)
    {
        for (var s = scope.Parent; s is not null; s = s.Parent)
        {
            if (s.Variables.ContainsKey(name))
            {
                warnings.Add(new AnalysisWarning(line, $"'{name}' shadows a variable from an outer scope"));
                break;
            }
        }
        scope.Variables[name] = new Variable { Name = name, Line = line, IsParameter = isParameter };
    }

    private static void WalkFunction(List<string> parameters, List<Stmt> body, Scope scope, List<AnalysisWarning> warnings)
    {
        var inner = new Scope { Parent = scope };
        foreach (var param in parameters)
            inner.Variables[param] = new Variable { Name = param, Line = 0, IsParameter = true };
        WalkList(body, inner, warnings);
        CloseScope(inner, warnings);
    }

    private static void WalkStmt(Stmt stmt, Scope scope, List<AnalysisWarning> warnings, bool isTopLevel = false)
    {
        switch (stmt)
        {
            case ExprStmt s: WalkExpr(s.Expression, scope, warnings); break;
            case LetStmt s:
                if (s.Initializer is not null) WalkExpr(s.Initializer, scope, warnings);
                if (!isTopLevel) Declare(scope, s.Name, s.Line, warnings);
                else scope.Variables[s.Name] = new Variable { Name = s.Name, Line = s.Line, Read = true };
                break;
            case BlockStmt s:
            {
                var inner = new Scope { Parent = scope };
                WalkList(s.Statements, inner, warnings);
                CloseScope(inner, warnings);
                break;
            }
            case IfStmt s:
                WalkExpr(s.Condition, scope, warnings);
                WalkStmt(s.Then, scope, warnings);
                if (s.Else is not null) WalkStmt(s.Else, scope, warnings);
                break;
            case WhileStmt s:
                WalkExpr(s.Condition, scope, warnings);
                WalkStmt(s.Body, scope, warnings);
                break;
            case ForStmt s:
            {
                var inner = new Scope { Parent = scope };
                if (s.Initializer is not null) WalkStmt(s.Initializer, inner, warnings);
                if (s.Condition is not null) WalkExpr(s.Condition, inner, warnings);
                if (s.Increment is not null) WalkExpr(s.Increment, inner, warnings);
                WalkStmt(s.Body, inner, warnings);
                CloseScope(inner, warnings);
                break;
            }
            case ReturnStmt s:
                if (s.Value is not null) WalkExpr(s.Value, scope, warnings);
                break;
            case FunctionStmt s:
                if (!isTopLevel) Declare(scope, s.Name, s.Line, warnings);
                else scope.Variables[s.Name] = new Variable { Name = s.Name, Line = s.Line, Read = true };
                WalkFunction(s.Params, s.Body, scope, warnings);
                break;
        }
    }

    private static void WalkExpr(Expr expr, Scope scope, List<AnalysisWarning> warnings)
    {
        switch (expr)
        {
            case VariableExpr v:
                for (var s = scope; s is not null; s = s.Parent)
                {
                    if (s.Variables.TryGetValue(v.Name, out var variable))
                    {
                        variable.Read = true;
                        break;
                    }
                }
                break;
            case AssignExpr a: WalkExpr(a.Value, scope, warnings); break;
            case BinaryExpr b: WalkExpr(b.Left, scope, warnings); WalkExpr(b.Right, scope, warnings); break;
            case LogicalExpr l: WalkExpr(l.Left, scope, warnings); WalkExpr(l.Right, scope, warnings); break;
            case UnaryExpr u: WalkExpr(u.Right, scope, warnings); break;
            case TernaryExpr t:
                WalkExpr(t.Condition, scope, warnings);
                WalkExpr(t.Then, scope, warnings);
                WalkExpr(t.Else, scope, warnings);
                break;
            case CallExpr c:
                WalkExpr(c.Callee, scope, warnings);
                foreach (var arg in c.Args) WalkExpr(arg, scope, warnings);
                break;
            case ArrayExpr a:
                foreach (var element in a.Elements) WalkExpr(element, scope, warnings);
                break;
            case MapExpr m:
                foreach (var (_, value) in m.Pairs) WalkExpr(value, scope, warnings);
                break;
            case IndexExpr i: WalkExpr(i.Target, scope, warnings); WalkExpr(i.Index, scope, warnings); break;
            case IndexAssignExpr i:
                WalkExpr(i.Target, scope, warnings);
                WalkExpr(i.Index, scope, warnings);
                WalkExpr(i.Value, scope, warnings);
                break;
            case InterpolatedExpr i:
                foreach (var part in i.Parts)
                    if (part is Expr e) WalkExpr(e, scope, warnings);
                break;
            case FunctionExpr f: WalkFunction(f.Params, f.Body, scope, warnings); break;
        }
    }
}
