namespace ForgeLang.Core;

/// <summary>
/// Single-pass AST-to-bytecode compiler. Locals live in stack slots,
/// captured locals become upvalues, everything else is a global looked up
/// by name. Nested functions compile recursively through child compilers
/// chained by <c>_enclosing</c>, which is how upvalue resolution walks out.
/// </summary>
public sealed class Compiler
{
    private sealed class Local
    {
        public string Name = "";
        public int Depth = -1; // -1 = declared but initializer not finished
        public bool IsCaptured;
    }

    private readonly record struct UpvalueRef(bool IsLocal, int Index);

    private sealed class LoopContext
    {
        public int ContinueTarget;      // bytecode offset to jump back to
        public int KeepLocals;          // locals that stay on the stack across break/continue
        public List<int> BreakJumps = new();
    }

    private readonly Compiler? _enclosing;
    private readonly CompiledFunction _function;
    private readonly bool _isScript;
    private readonly List<Local> _locals = new();
    private readonly List<UpvalueRef> _upvalues = new();
    private readonly List<LoopContext> _loops = new();
    private int _scopeDepth;

    private Compiler(Compiler? enclosing, string name, bool isScript)
    {
        _enclosing = enclosing;
        _isScript = isScript;
        _function = new CompiledFunction { Name = name };
        // Slot 0 holds the closure itself (or is unused in the script).
        _locals.Add(new Local { Name = "", Depth = 0 });
    }

    public static CompiledFunction CompileScript(List<Stmt> program)
    {
        var compiler = new Compiler(null, "<script>", isScript: true);
        foreach (var stmt in program) compiler.CompileStmt(stmt);
        compiler.Emit(OpCode.Nil, program.LastOrDefault()?.Line ?? 1);
        compiler.Emit(OpCode.Return, program.LastOrDefault()?.Line ?? 1);
        return compiler._function;
    }

    private Chunk Chunk => _function.Chunk;
    private static ForgeCompileError Error(int line, string message) => new("compile", line, message);

    private void Emit(OpCode op, int line) => Chunk.Write(op, line);
    private void EmitByte(int value, int line) => Chunk.Write((byte)value, line);
    private void EmitShort(OpCode op, int operand, int line)
    {
        Emit(op, line);
        Chunk.WriteShort(operand, line);
    }
    private int EmitJump(OpCode op, int line)
    {
        Emit(op, line);
        Chunk.WriteShort(0xffff, line);
        return Chunk.Count - 2;
    }
    private void PatchJump(int offset, int line)
    {
        var jump = Chunk.Count - offset - 2;
        if (jump > 0xffff) throw Error(line, "jump target too far (function too large)");
        Chunk.Code[offset] = (byte)((jump >> 8) & 0xff);
        Chunk.Code[offset + 1] = (byte)(jump & 0xff);
    }
    private void EmitLoop(int loopStart, int line)
    {
        Emit(OpCode.Loop, line);
        var offset = Chunk.Count - loopStart + 2;
        if (offset > 0xffff) throw Error(line, "loop body too large");
        Chunk.WriteShort(offset, line);
    }
    private int IdentifierConstant(string name) => Chunk.AddConstant(name);
    private void EmitConstant(object? value, int line)
    {
        var index = Chunk.AddConstant(value);
        if (index > 0xffff) throw Error(line, "too many constants in one function");
        EmitShort(OpCode.Constant, index, line);
    }

    // ---- scopes & variables ----

    private void BeginScope() => _scopeDepth++;

    private void EndScope(int line)
    {
        _scopeDepth--;
        while (_locals.Count > 0 && _locals[^1].Depth > _scopeDepth)
        {
            Emit(_locals[^1].IsCaptured ? OpCode.CloseUpvalue : OpCode.Pop, line);
            _locals.RemoveAt(_locals.Count - 1);
        }
    }

    private void DeclareVariable(string name, int line)
    {
        if (_scopeDepth == 0) return; // global
        for (var i = _locals.Count - 1; i >= 0; i--)
        {
            var local = _locals[i];
            if (local.Depth != -1 && local.Depth < _scopeDepth) break;
            if (local.Name == name)
                throw Error(line, $"already a variable named '{name}' in this scope");
        }
        if (_locals.Count >= 256) throw Error(line, "too many local variables in one function");
        _locals.Add(new Local { Name = name, Depth = -1 });
    }

    private void DefineVariable(int globalConstant, int line)
    {
        if (_scopeDepth > 0)
        {
            _locals[^1].Depth = _scopeDepth; // mark initialized; value stays on stack
            return;
        }
        EmitShort(OpCode.DefineGlobal, globalConstant, line);
    }

    private int ResolveLocal(string name, int line)
    {
        for (var i = _locals.Count - 1; i >= 0; i--)
        {
            if (_locals[i].Name != name) continue;
            if (_locals[i].Depth == -1)
                throw Error(line, $"cannot read local variable '{name}' in its own initializer");
            return i;
        }
        return -1;
    }

    private int AddUpvalue(bool isLocal, int index, int line)
    {
        for (var i = 0; i < _upvalues.Count; i++)
            if (_upvalues[i].IsLocal == isLocal && _upvalues[i].Index == index) return i;
        if (_upvalues.Count >= 256) throw Error(line, "too many captured variables in one function");
        _upvalues.Add(new UpvalueRef(isLocal, index));
        _function.UpvalueCount = _upvalues.Count;
        return _upvalues.Count - 1;
    }

    private int ResolveUpvalue(string name, int line)
    {
        if (_enclosing is null) return -1;
        var local = _enclosing.ResolveLocal(name, line);
        if (local != -1)
        {
            _enclosing._locals[local].IsCaptured = true;
            return AddUpvalue(isLocal: true, local, line);
        }
        var upvalue = _enclosing.ResolveUpvalue(name, line);
        if (upvalue != -1) return AddUpvalue(isLocal: false, upvalue, line);
        return -1;
    }

    private (OpCode Get, OpCode Set, int Arg) ResolveVariable(string name, int line)
    {
        var local = ResolveLocal(name, line);
        if (local != -1) return (OpCode.GetLocal, OpCode.SetLocal, local);
        var upvalue = ResolveUpvalue(name, line);
        if (upvalue != -1) return (OpCode.GetUpvalue, OpCode.SetUpvalue, upvalue);
        return (OpCode.GetGlobal, OpCode.SetGlobal, IdentifierConstant(name));
    }

    private void EmitVariableAccess(OpCode op, int arg, int line)
    {
        if (op is OpCode.GetGlobal or OpCode.SetGlobal) EmitShort(op, arg, line);
        else { Emit(op, line); EmitByte(arg, line); }
    }

    // ---- statements ----

    private void CompileStmt(Stmt stmt)
    {
        switch (stmt)
        {
            case ExprStmt expr:
                CompileExpr(expr.Expression);
                Emit(OpCode.Pop, expr.Line);
                break;
            case LetStmt let:
            {
                var global = IdentifierConstant(let.Name);
                DeclareVariable(let.Name, let.Line);
                if (let.Initializer is not null) CompileExpr(let.Initializer);
                else Emit(OpCode.Nil, let.Line);
                DefineVariable(global, let.Line);
                break;
            }
            case BlockStmt block:
                BeginScope();
                foreach (var inner in block.Statements) CompileStmt(inner);
                EndScope(block.Line);
                break;
            case IfStmt ifStmt:
            {
                CompileExpr(ifStmt.Condition);
                var thenJump = EmitJump(OpCode.JumpIfFalse, ifStmt.Line);
                Emit(OpCode.Pop, ifStmt.Line);
                CompileStmt(ifStmt.Then);
                var elseJump = EmitJump(OpCode.Jump, ifStmt.Line);
                PatchJump(thenJump, ifStmt.Line);
                Emit(OpCode.Pop, ifStmt.Line);
                if (ifStmt.Else is not null) CompileStmt(ifStmt.Else);
                PatchJump(elseJump, ifStmt.Line);
                break;
            }
            case WhileStmt whileStmt:
            {
                var loopStart = Chunk.Count;
                CompileExpr(whileStmt.Condition);
                var exitJump = EmitJump(OpCode.JumpIfFalse, whileStmt.Line);
                Emit(OpCode.Pop, whileStmt.Line);
                var loop = new LoopContext { ContinueTarget = loopStart, KeepLocals = _locals.Count };
                _loops.Add(loop);
                CompileStmt(whileStmt.Body);
                _loops.RemoveAt(_loops.Count - 1);
                EmitLoop(loopStart, whileStmt.Line);
                PatchJump(exitJump, whileStmt.Line);
                Emit(OpCode.Pop, whileStmt.Line); // the condition value
                // Breaks land after that Pop: on the break path the condition
                // was already popped when the body was entered.
                foreach (var breakJump in loop.BreakJumps) PatchJump(breakJump, whileStmt.Line);
                break;
            }
            case ForStmt forStmt:
                CompileFor(forStmt);
                break;
            case ReturnStmt ret:
            {
                if (_isScript) throw Error(ret.Line, "cannot return from top-level code");
                if (ret.Value is not null) CompileExpr(ret.Value);
                else Emit(OpCode.Nil, ret.Line);
                Emit(OpCode.Return, ret.Line);
                break;
            }
            case BreakStmt breakStmt:
            {
                if (_loops.Count == 0) throw Error(breakStmt.Line, "'break' outside of a loop");
                var loop = _loops[^1];
                PopLocalsDownTo(loop.KeepLocals, breakStmt.Line);
                loop.BreakJumps.Add(EmitJump(OpCode.Jump, breakStmt.Line));
                break;
            }
            case ContinueStmt continueStmt:
            {
                if (_loops.Count == 0) throw Error(continueStmt.Line, "'continue' outside of a loop");
                var loop = _loops[^1];
                PopLocalsDownTo(loop.KeepLocals, continueStmt.Line);
                EmitLoop(loop.ContinueTarget, continueStmt.Line);
                break;
            }
            case FunctionStmt function:
            {
                var global = IdentifierConstant(function.Name);
                DeclareVariable(function.Name, function.Line);
                if (_scopeDepth > 0) _locals[^1].Depth = _scopeDepth; // allow recursion
                CompileFunction(function.Name, function.Params, function.Body, function.Line);
                DefineVariable(global, function.Line);
                break;
            }
        }
    }

    private void CompileFor(ForStmt forStmt)
    {
        BeginScope();
        if (forStmt.Initializer is not null) CompileStmt(forStmt.Initializer);

        var loopStart = Chunk.Count;
        int exitJump = -1;
        if (forStmt.Condition is not null)
        {
            CompileExpr(forStmt.Condition);
            exitJump = EmitJump(OpCode.JumpIfFalse, forStmt.Line);
            Emit(OpCode.Pop, forStmt.Line);
        }

        // Layout: [cond] jump-to-body, [increment, loop-to-cond], body, loop-to-increment.
        // Continue jumps to the increment, break jumps past everything.
        int bodyJump = -1;
        var incrementStart = loopStart;
        if (forStmt.Increment is not null)
        {
            bodyJump = EmitJump(OpCode.Jump, forStmt.Line);
            incrementStart = Chunk.Count;
            CompileExpr(forStmt.Increment);
            Emit(OpCode.Pop, forStmt.Line);
            EmitLoop(loopStart, forStmt.Line);
            loopStart = incrementStart;
            PatchJump(bodyJump, forStmt.Line);
        }

        var loop = new LoopContext { ContinueTarget = incrementStart, KeepLocals = _locals.Count };
        _loops.Add(loop);
        CompileStmt(forStmt.Body);
        _loops.RemoveAt(_loops.Count - 1);

        EmitLoop(loopStart, forStmt.Line);
        if (exitJump != -1)
        {
            PatchJump(exitJump, forStmt.Line);
            Emit(OpCode.Pop, forStmt.Line); // the condition value
        }
        // As with while: breaks skip the condition Pop (already popped on
        // body entry) and land where EndScope removes the loop variable.
        foreach (var breakJump in loop.BreakJumps) PatchJump(breakJump, forStmt.Line);
        EndScope(forStmt.Line);
    }

    /// <summary>Emits pops/close-upvalues for locals above <paramref name="keep"/>,
    /// without forgetting them (the compiler still needs them after the jump).</summary>
    private void PopLocalsDownTo(int keep, int line)
    {
        for (var i = _locals.Count - 1; i >= keep; i--)
            Emit(_locals[i].IsCaptured ? OpCode.CloseUpvalue : OpCode.Pop, line);
    }

    private void CompileFunction(string? name, List<string> parameters, List<Stmt> body, int line)
    {
        var child = new Compiler(this, name ?? "<anonymous>", isScript: false)
        {
            _scopeDepth = 1,
        };
        child._function.Arity = parameters.Count;
        foreach (var param in parameters)
        {
            child.DeclareVariable(param, line);
            child._locals[^1].Depth = 1;
        }
        foreach (var stmt in body) child.CompileStmt(stmt);
        child.Emit(OpCode.Nil, line);
        child.Emit(OpCode.Return, line);

        var index = Chunk.AddConstant(child._function);
        if (index > 0xffff) throw Error(line, "too many constants in one function");
        EmitShort(OpCode.Closure, index, line);
        foreach (var upvalue in child._upvalues)
        {
            EmitByte(upvalue.IsLocal ? 1 : 0, line);
            EmitByte(upvalue.Index, line);
        }
    }

    // ---- expressions ----

    private void CompileExpr(Expr expr)
    {
        switch (expr)
        {
            case LiteralExpr literal:
                switch (literal.Value)
                {
                    case null: Emit(OpCode.Nil, literal.Line); break;
                    case true: Emit(OpCode.True, literal.Line); break;
                    case false: Emit(OpCode.False, literal.Line); break;
                    default: EmitConstant(literal.Value, literal.Line); break;
                }
                break;
            case VariableExpr variable:
            {
                var (get, _, arg) = ResolveVariable(variable.Name, variable.Line);
                EmitVariableAccess(get, arg, variable.Line);
                break;
            }
            case AssignExpr assign:
            {
                var (_, set, arg) = ResolveVariable(assign.Name, assign.Line);
                CompileExpr(assign.Value);
                EmitVariableAccess(set, arg, assign.Line);
                break;
            }
            case BinaryExpr binary:
                CompileBinary(binary);
                break;
            case LogicalExpr logical:
            {
                CompileExpr(logical.Left);
                if (logical.Op == TokenType.OrOr)
                {
                    var elseJump = EmitJump(OpCode.JumpIfFalse, logical.Line);
                    var endJump = EmitJump(OpCode.Jump, logical.Line);
                    PatchJump(elseJump, logical.Line);
                    Emit(OpCode.Pop, logical.Line);
                    CompileExpr(logical.Right);
                    PatchJump(endJump, logical.Line);
                }
                else
                {
                    var endJump = EmitJump(OpCode.JumpIfFalse, logical.Line);
                    Emit(OpCode.Pop, logical.Line);
                    CompileExpr(logical.Right);
                    PatchJump(endJump, logical.Line);
                }
                break;
            }
            case UnaryExpr unary:
                CompileExpr(unary.Right);
                Emit(unary.Op == TokenType.Bang ? OpCode.Not : OpCode.Negate, unary.Line);
                break;
            case TernaryExpr ternary:
            {
                CompileExpr(ternary.Condition);
                var elseJump = EmitJump(OpCode.JumpIfFalse, ternary.Line);
                Emit(OpCode.Pop, ternary.Line);
                CompileExpr(ternary.Then);
                var endJump = EmitJump(OpCode.Jump, ternary.Line);
                PatchJump(elseJump, ternary.Line);
                Emit(OpCode.Pop, ternary.Line);
                CompileExpr(ternary.Else);
                PatchJump(endJump, ternary.Line);
                break;
            }
            case CallExpr call:
            {
                CompileExpr(call.Callee);
                foreach (var arg in call.Args) CompileExpr(arg);
                Emit(OpCode.Call, call.Line);
                EmitByte(call.Args.Count, call.Line);
                break;
            }
            case ArrayExpr array:
                foreach (var element in array.Elements) CompileExpr(element);
                EmitShort(OpCode.Array, array.Elements.Count, array.Line);
                break;
            case MapExpr map:
                foreach (var (key, value) in map.Pairs)
                {
                    EmitConstant(key, map.Line);
                    CompileExpr(value);
                }
                EmitShort(OpCode.Map, map.Pairs.Count, map.Line);
                break;
            case IndexExpr index:
                CompileExpr(index.Target);
                CompileExpr(index.Index);
                Emit(OpCode.Index, index.Line);
                break;
            case IndexAssignExpr indexAssign:
                CompileExpr(indexAssign.Target);
                CompileExpr(indexAssign.Index);
                if (indexAssign.Value is BinaryExpr { Left: LiteralExpr { Value: Parser.CompoundMarker } } compound)
                {
                    // a[i] += v: duplicate target+index, read current, combine.
                    Emit(OpCode.Dup2, indexAssign.Line);
                    Emit(OpCode.Index, indexAssign.Line);
                    CompileExpr(compound.Right);
                    Emit(BinaryOpCode(compound.Op), compound.Line);
                }
                else CompileExpr(indexAssign.Value);
                Emit(OpCode.IndexSet, indexAssign.Line);
                break;
            case InterpolatedExpr interpolated:
            {
                var first = true;
                foreach (var part in interpolated.Parts)
                {
                    if (part is string text)
                    {
                        if (text.Length == 0 && !first) continue;
                        EmitConstant(text, interpolated.Line);
                    }
                    else CompileExpr((Expr)part);
                    if (!first) Emit(OpCode.Add, interpolated.Line);
                    first = false;
                }
                if (first) EmitConstant("", interpolated.Line);
                break;
            }
            case FunctionExpr function:
                CompileFunction(function.Name, function.Params, function.Body, function.Line);
                break;
            default:
                throw Error(expr.Line, $"unsupported expression {expr.GetType().Name}");
        }
    }

    private void CompileBinary(BinaryExpr binary)
    {
        // >= and <= compile as negated < and > so the VM needs fewer opcodes.
        if (binary.Op is TokenType.GreaterEqual or TokenType.LessEqual)
        {
            CompileExpr(binary.Left);
            CompileExpr(binary.Right);
            Emit(binary.Op == TokenType.GreaterEqual ? OpCode.Less : OpCode.Greater, binary.Line);
            Emit(OpCode.Not, binary.Line);
            return;
        }
        CompileExpr(binary.Left);
        CompileExpr(binary.Right);
        Emit(BinaryOpCode(binary.Op), binary.Line);
        if (binary.Op == TokenType.BangEqual) Emit(OpCode.Not, binary.Line);
    }

    private static OpCode BinaryOpCode(TokenType op) => op switch
    {
        TokenType.Plus => OpCode.Add,
        TokenType.Minus => OpCode.Subtract,
        TokenType.Star => OpCode.Multiply,
        TokenType.Slash => OpCode.Divide,
        TokenType.Percent => OpCode.Modulo,
        TokenType.EqualEqual or TokenType.BangEqual => OpCode.Equal,
        TokenType.Greater => OpCode.Greater,
        TokenType.Less => OpCode.Less,
        _ => throw new InvalidOperationException($"no opcode for {op}"),
    };
}
