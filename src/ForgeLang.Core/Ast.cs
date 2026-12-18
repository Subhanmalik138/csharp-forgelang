namespace ForgeLang.Core;

/// <summary>AST nodes. Every node carries the source line it came from so the
/// compiler can stamp bytecode with line numbers for runtime traces.</summary>
public abstract record Expr(int Line);
public sealed record LiteralExpr(int Line, object? Value) : Expr(Line);
public sealed record VariableExpr(int Line, string Name) : Expr(Line);
public sealed record AssignExpr(int Line, string Name, Expr Value) : Expr(Line);
public sealed record BinaryExpr(int Line, Expr Left, TokenType Op, Expr Right) : Expr(Line);
public sealed record LogicalExpr(int Line, Expr Left, TokenType Op, Expr Right) : Expr(Line);
public sealed record UnaryExpr(int Line, TokenType Op, Expr Right) : Expr(Line);
public sealed record TernaryExpr(int Line, Expr Condition, Expr Then, Expr Else) : Expr(Line);
public sealed record CallExpr(int Line, Expr Callee, List<Expr> Args) : Expr(Line);
public sealed record ArrayExpr(int Line, List<Expr> Elements) : Expr(Line);
public sealed record MapExpr(int Line, List<(string Key, Expr Value)> Pairs) : Expr(Line);
public sealed record IndexExpr(int Line, Expr Target, Expr Index) : Expr(Line);
public sealed record IndexAssignExpr(int Line, Expr Target, Expr Index, Expr Value) : Expr(Line);
/// <summary>String interpolation: alternating literal text and expressions,
/// starting and ending with literal text.</summary>
public sealed record InterpolatedExpr(int Line, List<object> Parts) : Expr(Line);
public sealed record FunctionExpr(int Line, string? Name, List<string> Params, List<Stmt> Body) : Expr(Line);

public abstract record Stmt(int Line);
public sealed record ExprStmt(int Line, Expr Expression) : Stmt(Line);
public sealed record LetStmt(int Line, string Name, Expr? Initializer) : Stmt(Line);
public sealed record BlockStmt(int Line, List<Stmt> Statements) : Stmt(Line);
public sealed record IfStmt(int Line, Expr Condition, Stmt Then, Stmt? Else) : Stmt(Line);
public sealed record WhileStmt(int Line, Expr Condition, Stmt Body) : Stmt(Line);
public sealed record ForStmt(int Line, Stmt? Initializer, Expr? Condition, Expr? Increment, Stmt Body) : Stmt(Line);
public sealed record ReturnStmt(int Line, Expr? Value) : Stmt(Line);
public sealed record BreakStmt(int Line) : Stmt(Line);
public sealed record ContinueStmt(int Line) : Stmt(Line);
public sealed record FunctionStmt(int Line, string Name, List<string> Params, List<Stmt> Body) : Stmt(Line);
