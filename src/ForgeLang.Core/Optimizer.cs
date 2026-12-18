namespace ForgeLang.Core;

/// <summary>
/// Constant folding over the AST before compilation. Only folds operations
/// that cannot fail or change meaning: division/modulo by zero, string
/// concatenation with non-literals, and anything with side effects are left
/// for the VM. Returns how many expressions were folded.
/// </summary>
public sealed class Optimizer
{
    private int _count;

    public static int Fold(List<Stmt> program)
    {
        var optimizer = new Optimizer();
        for (var i = 0; i < program.Count; i++) program[i] = optimizer.FoldStmt(program[i]);
        return optimizer._count;
    }

    private Stmt FoldStmt(Stmt stmt) => stmt switch
    {
        ExprStmt s => s with { Expression = FoldExpr(s.Expression) },
        LetStmt s => s.Initializer is null ? s : s with { Initializer = FoldExpr(s.Initializer) },
        BlockStmt s => s with { Statements = FoldList(s.Statements) },
        IfStmt s => s with
        {
            Condition = FoldExpr(s.Condition),
            Then = FoldStmt(s.Then),
            Else = s.Else is null ? null : FoldStmt(s.Else),
        },
        WhileStmt s => s with { Condition = FoldExpr(s.Condition), Body = FoldStmt(s.Body) },
        ForStmt s => s with
        {
            Initializer = s.Initializer is null ? null : FoldStmt(s.Initializer),
            Condition = s.Condition is null ? null : FoldExpr(s.Condition),
            Increment = s.Increment is null ? null : FoldExpr(s.Increment),
            Body = FoldStmt(s.Body),
        },
        ReturnStmt s => s.Value is null ? s : s with { Value = FoldExpr(s.Value) },
        FunctionStmt s => s with { Body = FoldList(s.Body) },
        _ => stmt,
    };

    private List<Stmt> FoldList(List<Stmt> statements)
    {
        var folded = new List<Stmt>(statements.Count);
        foreach (var stmt in statements) folded.Add(FoldStmt(stmt));
        return folded;
    }

    private Expr FoldExpr(Expr expr)
    {
        var folded = expr switch
        {
            BinaryExpr b => b with { Left = FoldExpr(b.Left), Right = FoldExpr(b.Right) },
            LogicalExpr l => l with { Left = FoldExpr(l.Left), Right = FoldExpr(l.Right) },
            UnaryExpr u => u with { Right = FoldExpr(u.Right) },
            TernaryExpr t => t with
            {
                Condition = FoldExpr(t.Condition),
                Then = FoldExpr(t.Then),
                Else = FoldExpr(t.Else),
            },
            AssignExpr a => a with { Value = FoldExpr(a.Value) },
            CallExpr c => c with
            {
                Callee = FoldExpr(c.Callee),
                Args = c.Args.Select(arg => FoldExpr(arg)).ToList(),
            },
            ArrayExpr a => a with { Elements = a.Elements.Select(e => FoldExpr(e)).ToList() },
            MapExpr m => m with
            {
                Pairs = m.Pairs.Select(p => (p.Key, FoldExpr(p.Value))).ToList(),
            },
            IndexExpr i => i with { Target = FoldExpr(i.Target), Index = FoldExpr(i.Index) },
            IndexAssignExpr i => i with
            {
                Target = FoldExpr(i.Target),
                Index = FoldExpr(i.Index),
                Value = FoldExpr(i.Value),
            },
            InterpolatedExpr i => i with
            {
                Parts = i.Parts.Select(p => p is Expr e ? (object)FoldExpr(e) : p).ToList(),
            },
            FunctionExpr f => f with { Body = FoldList(f.Body) },
            _ => expr,
        };

        if (TryFold(folded, out var literal))
        {
            _count++;
            return literal;
        }
        return folded;
    }

    private static bool TryFold(Expr expr, out Expr literal)
    {
        literal = expr;
        switch (expr)
        {
            case UnaryExpr { Op: TokenType.Minus, Right: LiteralExpr { Value: double d } } u:
                literal = new LiteralExpr(u.Line, -d);
                return true;
            case UnaryExpr { Op: TokenType.Bang, Right: LiteralExpr inner } u:
                literal = new LiteralExpr(u.Line, !Values.IsTruthy(inner.Value));
                return true;
            case LogicalExpr { Left: LiteralExpr left } l:
                // true || x -> true; false && x -> false. The other cases keep
                // the right side, so they are not folded to a literal.
                if (l.Op == TokenType.OrOr && Values.IsTruthy(left.Value))
                {
                    literal = new LiteralExpr(l.Line, left.Value);
                    return true;
                }
                if (l.Op == TokenType.AndAnd && !Values.IsTruthy(left.Value))
                {
                    literal = new LiteralExpr(l.Line, left.Value);
                    return true;
                }
                return false;
            case TernaryExpr { Condition: LiteralExpr cond } t:
                literal = Values.IsTruthy(cond.Value) ? t.Then : t.Else;
                return literal is LiteralExpr;
            case BinaryExpr { Left: LiteralExpr left, Right: LiteralExpr right } b:
                return TryFoldBinary(b, left.Value, right.Value, out literal);
            default:
                return false;
        }
    }

    private static bool TryFoldBinary(BinaryExpr binary, object? a, object? b, out Expr literal)
    {
        literal = binary;
        object? result;
        switch (binary.Op)
        {
            case TokenType.Plus when a is double da && b is double db: result = da + db; break;
            case TokenType.Plus when a is string sa && b is string sb: result = sa + sb; break;
            case TokenType.Minus when a is double da && b is double db: result = da - db; break;
            case TokenType.Star when a is double da && b is double db: result = da * db; break;
            case TokenType.Slash when a is double da && b is double db && db != 0: result = da / db; break;
            case TokenType.Percent when a is double da && b is double db && db != 0: result = da % db; break;
            case TokenType.EqualEqual: result = Values.AreEqual(a, b); break;
            case TokenType.BangEqual: result = !Values.AreEqual(a, b); break;
            case TokenType.Greater when a is double da && b is double db: result = da > db; break;
            case TokenType.Less when a is double da && b is double db: result = da < db; break;
            case TokenType.GreaterEqual when a is double da && b is double db: result = da >= db; break;
            case TokenType.LessEqual when a is double da && b is double db: result = da <= db; break;
            default: return false;
        }
        literal = new LiteralExpr(binary.Line, result);
        return true;
    }
}
