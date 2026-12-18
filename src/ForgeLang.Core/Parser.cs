namespace ForgeLang.Core;

/// <summary>
/// Recursive-descent parser with precedence climbing for expressions.
/// Precedence (low to high): assignment, ternary, ||, &amp;&amp;, equality,
/// comparison, term, factor, unary, call/index, primary.
/// </summary>
public sealed class Parser
{
    private readonly List<Token> _tokens;
    private int _current;

    public Parser(List<Token> tokens) => _tokens = tokens;

    public static List<Stmt> ParseProgram(string source) =>
        new Parser(new Lexer(source).ScanAll()).ParseAll();

    public List<Stmt> ParseAll()
    {
        var statements = new List<Stmt>();
        while (!Check(TokenType.Eof)) statements.Add(Declaration());
        return statements;
    }

    /// <summary>Parses a single expression and requires EOF (used for ${} parts).</summary>
    public Expr ParseSingleExpression()
    {
        var expr = Expression();
        if (!Check(TokenType.Eof))
            throw Error(Peek(), $"unexpected '{Peek().Lexeme}' in interpolation");
        return expr;
    }

    private Token Peek() => _tokens[_current];
    private Token Previous() => _tokens[_current - 1];
    private bool Check(TokenType type) => Peek().Type == type;
    private bool AtEnd() => Check(TokenType.Eof);
    private Token Advance() { if (!AtEnd()) _current++; return Previous(); }
    private bool Match(params TokenType[] types)
    {
        if (!types.Contains(Peek().Type)) return false;
        Advance();
        return true;
    }
    private Token Consume(TokenType type, string message)
    {
        if (Check(type)) return Advance();
        throw Error(Peek(), message);
    }
    private static ForgeCompileError Error(Token token, string message) =>
        new("parse", token.Line,
            token.Type == TokenType.Eof ? $"{message} (at end of input)" : $"{message} (near '{token.Lexeme}')");

    // ---- declarations & statements ----

    private Stmt Declaration()
    {
        if (Match(TokenType.Let)) return LetDeclaration();
        if (Match(TokenType.Fn) && Check(TokenType.Identifier)) return FunctionDeclaration();
        return Statement();
    }

    private Stmt LetDeclaration()
    {
        var name = Consume(TokenType.Identifier, "expected variable name after 'let'");
        Expr? initializer = null;
        if (Match(TokenType.Equal)) initializer = Expression();
        Consume(TokenType.Semicolon, "expected ';' after variable declaration");
        return new LetStmt(name.Line, name.Lexeme, initializer);
    }

    private Stmt FunctionDeclaration()
    {
        var name = Consume(TokenType.Identifier, "expected function name");
        var (parameters, body) = FunctionRest(name);
        return new FunctionStmt(name.Line, name.Lexeme, parameters, body);
    }

    private (List<string>, List<Stmt>) FunctionRest(Token nameToken)
    {
        Consume(TokenType.LeftParen, "expected '(' after function name");
        var parameters = new List<string>();
        if (!Check(TokenType.RightParen))
        {
            do
            {
                if (parameters.Count >= 255) throw Error(Peek(), "cannot have more than 255 parameters");
                var param = Consume(TokenType.Identifier, "expected parameter name");
                if (parameters.Contains(param.Lexeme))
                    throw Error(param, $"duplicate parameter '{param.Lexeme}'");
                parameters.Add(param.Lexeme);
            } while (Match(TokenType.Comma));
        }
        Consume(TokenType.RightParen, "expected ')' after parameters");
        Consume(TokenType.LeftBrace, "expected '{' before function body");
        return (parameters, Block());
    }

    private List<Stmt> Block()
    {
        var statements = new List<Stmt>();
        while (!Check(TokenType.RightBrace) && !AtEnd()) statements.Add(Declaration());
        Consume(TokenType.RightBrace, "expected '}' after block");
        return statements;
    }

    private Stmt Statement()
    {
        var line = Peek().Line;
        if (Match(TokenType.If)) return IfStatement(line);
        if (Match(TokenType.While)) return WhileStatement(line);
        if (Match(TokenType.For)) return ForStatement(line);
        if (Match(TokenType.Return))
        {
            Expr? value = Check(TokenType.Semicolon) ? null : Expression();
            Consume(TokenType.Semicolon, "expected ';' after return value");
            return new ReturnStmt(line, value);
        }
        if (Match(TokenType.Break))
        {
            Consume(TokenType.Semicolon, "expected ';' after 'break'");
            return new BreakStmt(line);
        }
        if (Match(TokenType.Continue))
        {
            Consume(TokenType.Semicolon, "expected ';' after 'continue'");
            return new ContinueStmt(line);
        }
        if (Match(TokenType.LeftBrace)) return new BlockStmt(line, Block());

        var expr = Expression();
        Consume(TokenType.Semicolon, "expected ';' after expression");
        return new ExprStmt(expr.Line, expr);
    }

    private Stmt IfStatement(int line)
    {
        Consume(TokenType.LeftParen, "expected '(' after 'if'");
        var condition = Expression();
        Consume(TokenType.RightParen, "expected ')' after if condition");
        var then = Statement();
        Stmt? otherwise = Match(TokenType.Else) ? Statement() : null;
        return new IfStmt(line, condition, then, otherwise);
    }

    private Stmt WhileStatement(int line)
    {
        Consume(TokenType.LeftParen, "expected '(' after 'while'");
        var condition = Expression();
        Consume(TokenType.RightParen, "expected ')' after while condition");
        return new WhileStmt(line, condition, Statement());
    }

    private Stmt ForStatement(int line)
    {
        Consume(TokenType.LeftParen, "expected '(' after 'for'");
        Stmt? initializer;
        if (Match(TokenType.Semicolon)) initializer = null;
        else if (Match(TokenType.Let)) initializer = LetDeclaration();
        else
        {
            var expr = Expression();
            Consume(TokenType.Semicolon, "expected ';' after for-loop initializer");
            initializer = new ExprStmt(expr.Line, expr);
        }

        Expr? condition = Check(TokenType.Semicolon) ? null : Expression();
        Consume(TokenType.Semicolon, "expected ';' after loop condition");
        Expr? increment = Check(TokenType.RightParen) ? null : Expression();
        Consume(TokenType.RightParen, "expected ')' after for clauses");
        return new ForStmt(line, initializer, condition, increment, Statement());
    }

    // ---- expressions ----

    private Expr Expression() => Assignment();

    private Expr Assignment()
    {
        var expr = Ternary();
        if (Match(TokenType.Equal, TokenType.PlusEqual, TokenType.MinusEqual,
                  TokenType.StarEqual, TokenType.SlashEqual))
        {
            var op = Previous();
            var value = Assignment(); // right-associative
            if (op.Type != TokenType.Equal)
            {
                var binaryOp = op.Type switch
                {
                    TokenType.PlusEqual => TokenType.Plus,
                    TokenType.MinusEqual => TokenType.Minus,
                    TokenType.StarEqual => TokenType.Star,
                    _ => TokenType.Slash,
                };
                // a[i] += v is handled by the compiler with Dup2, so it needs
                // the raw value, not a pre-built binary node.
                if (expr is IndexExpr index)
                    return new IndexAssignExpr(op.Line, index.Target, index.Index,
                        new BinaryExpr(op.Line, new LiteralExpr(op.Line, CompoundMarker.Instance), binaryOp, value));
                value = new BinaryExpr(op.Line, expr, binaryOp, value);
            }
            return expr switch
            {
                VariableExpr variable => new AssignExpr(op.Line, variable.Name, value),
                IndexExpr index => new IndexAssignExpr(op.Line, index.Target, index.Index, value),
                _ => throw Error(op, "invalid assignment target"),
            };
        }
        return expr;
    }

    /// <summary>Marker literal meaning "the current indexed value" inside a
    /// compound index assignment; the compiler replaces it with Dup2+Index.</summary>
    internal sealed class CompoundMarker
    {
        public static readonly CompoundMarker Instance = new();
        private CompoundMarker() { }
    }

    private Expr Ternary()
    {
        var expr = Or();
        if (Match(TokenType.Question))
        {
            var line = Previous().Line;
            var then = Expression();
            Consume(TokenType.Colon, "expected ':' in ternary expression");
            var otherwise = Ternary();
            return new TernaryExpr(line, expr, then, otherwise);
        }
        return expr;
    }

    private Expr Or()
    {
        var expr = And();
        while (Match(TokenType.OrOr))
        {
            var op = Previous();
            expr = new LogicalExpr(op.Line, expr, op.Type, And());
        }
        return expr;
    }

    private Expr And()
    {
        var expr = Equality();
        while (Match(TokenType.AndAnd))
        {
            var op = Previous();
            expr = new LogicalExpr(op.Line, expr, op.Type, Equality());
        }
        return expr;
    }

    private Expr Equality()
    {
        var expr = Comparison();
        while (Match(TokenType.BangEqual, TokenType.EqualEqual))
        {
            var op = Previous();
            expr = new BinaryExpr(op.Line, expr, op.Type, Comparison());
        }
        return expr;
    }

    private Expr Comparison()
    {
        var expr = Term();
        while (Match(TokenType.Greater, TokenType.GreaterEqual, TokenType.Less, TokenType.LessEqual))
        {
            var op = Previous();
            expr = new BinaryExpr(op.Line, expr, op.Type, Term());
        }
        return expr;
    }

    private Expr Term()
    {
        var expr = Factor();
        while (Match(TokenType.Minus, TokenType.Plus))
        {
            var op = Previous();
            expr = new BinaryExpr(op.Line, expr, op.Type, Factor());
        }
        return expr;
    }

    private Expr Factor()
    {
        var expr = Unary();
        while (Match(TokenType.Slash, TokenType.Star, TokenType.Percent))
        {
            var op = Previous();
            expr = new BinaryExpr(op.Line, expr, op.Type, Unary());
        }
        return expr;
    }

    private Expr Unary()
    {
        if (Match(TokenType.Bang, TokenType.Minus))
        {
            var op = Previous();
            return new UnaryExpr(op.Line, op.Type, Unary());
        }
        return Call();
    }

    private Expr Call()
    {
        var expr = Primary();
        while (true)
        {
            if (Match(TokenType.LeftParen))
            {
                var args = new List<Expr>();
                if (!Check(TokenType.RightParen))
                {
                    do
                    {
                        if (args.Count >= 255) throw Error(Peek(), "cannot have more than 255 arguments");
                        args.Add(Expression());
                    } while (Match(TokenType.Comma));
                }
                var close = Consume(TokenType.RightParen, "expected ')' after arguments");
                expr = new CallExpr(close.Line, expr, args);
            }
            else if (Match(TokenType.LeftBracket))
            {
                var line = Previous().Line;
                var index = Expression();
                Consume(TokenType.RightBracket, "expected ']' after index");
                expr = new IndexExpr(line, expr, index);
            }
            else return expr;
        }
    }

    private Expr Primary()
    {
        var token = Peek();
        if (Match(TokenType.False)) return new LiteralExpr(token.Line, false);
        if (Match(TokenType.True)) return new LiteralExpr(token.Line, true);
        if (Match(TokenType.Nil)) return new LiteralExpr(token.Line, null);
        if (Match(TokenType.Number, TokenType.String))
            return new LiteralExpr(token.Line, token.Literal);
        if (Match(TokenType.InterpolatedString))
            return Interpolated(token);
        if (Match(TokenType.Identifier)) return new VariableExpr(token.Line, token.Lexeme);
        if (Match(TokenType.Fn))
        {
            string? name = Match(TokenType.Identifier) ? Previous().Lexeme : null;
            var (parameters, body) = FunctionRest(token);
            return new FunctionExpr(token.Line, name, parameters, body);
        }
        if (Match(TokenType.LeftParen))
        {
            var expr = Expression();
            Consume(TokenType.RightParen, "expected ')' after expression");
            return expr;
        }
        if (Match(TokenType.LeftBracket))
        {
            var elements = new List<Expr>();
            if (!Check(TokenType.RightBracket))
            {
                do { elements.Add(Expression()); } while (Match(TokenType.Comma));
            }
            Consume(TokenType.RightBracket, "expected ']' after array literal");
            return new ArrayExpr(token.Line, elements);
        }
        if (Match(TokenType.LeftBrace))
        {
            var pairs = new List<(string, Expr)>();
            if (!Check(TokenType.RightBrace))
            {
                do
                {
                    string key;
                    if (Match(TokenType.String)) key = (string)Previous().Literal!;
                    else if (Match(TokenType.Identifier)) key = Previous().Lexeme;
                    else throw Error(Peek(), "expected map key (string or identifier)");
                    Consume(TokenType.Colon, "expected ':' after map key");
                    pairs.Add((key, Expression()));
                } while (Match(TokenType.Comma));
            }
            Consume(TokenType.RightBrace, "expected '}' after map literal");
            return new MapExpr(token.Line, pairs);
        }
        throw Error(token, "expected expression");
    }

    private Expr Interpolated(Token token)
    {
        var parts = new List<object>();
        var raw = token.Parts!;
        for (var i = 0; i < raw.Count; i++)
        {
            if (i % 2 == 0) parts.Add(raw[i]);
            else
            {
                var sub = new Parser(new Lexer(raw[i]).ScanAll());
                try { parts.Add(sub.ParseSingleExpression()); }
                catch (ForgeCompileError ex)
                {
                    throw new ForgeCompileError(ex.Phase, token.Line, ex.Message);
                }
            }
        }
        return new InterpolatedExpr(token.Line, parts);
    }
}
