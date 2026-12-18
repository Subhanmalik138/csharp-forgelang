namespace ForgeLang.Core;

/// <summary>
/// Stack-based bytecode VM. Call frames share one value stack; a frame's
/// slots start at the callee position, so locals are stack offsets.
/// Open upvalues form a list sorted by stack index so closing a scope is
/// a walk from the head. Reusable across Interpret calls (the REPL relies
/// on globals persisting); after a runtime error the stack is reset.
/// </summary>
public sealed class Vm
{
    private const int MaxFrames = 1024;
    private const int MaxStack = 65536;

    private sealed class CallFrame
    {
        public required ForgeClosure Closure;
        public int Ip;
        public int Slots; // stack index of slot 0 (the closure)
        public Chunk Chunk => Closure.Function.Chunk;
    }

    private readonly List<object?> _stack = new();
    private readonly List<CallFrame> _frames = new();
    private Upvalue? _openUpvalues;

    public Dictionary<string, object?> Globals { get; } = new();
    public TextWriter Output { get; set; } = Console.Out;

    public Vm()
    {
        foreach (var native in Natives.All()) Globals[native.Name] = native;
    }

    public void Interpret(CompiledFunction script)
    {
        var closure = new ForgeClosure(script);
        Push(closure);
        Call(closure, 0);
        try
        {
            Run();
        }
        catch (ForgeRuntimeError error)
        {
            error.Trace.AddRange(BuildTrace());
            Reset();
            throw;
        }
    }

    private void Reset()
    {
        _stack.Clear();
        _frames.Clear();
        _openUpvalues = null;
    }

    private IEnumerable<string> BuildTrace()
    {
        for (var i = _frames.Count - 1; i >= 0; i--)
        {
            var frame = _frames[i];
            var line = frame.Ip > 0 ? frame.Chunk.Lines[Math.Min(frame.Ip - 1, frame.Chunk.Count - 1)] : 1;
            yield return $"at {frame.Closure.Function.Name} (line {line})";
        }
    }

    // ---- stack helpers ----

    private void Push(object? value)
    {
        if (_stack.Count >= MaxStack) throw new ForgeRuntimeError("stack overflow");
        _stack.Add(value);
    }
    private object? Pop()
    {
        var value = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        return value;
    }
    private object? Peek(int distance = 0) => _stack[_stack.Count - 1 - distance];

    private CallFrame Frame => _frames[^1];
    private byte ReadByte() => Frame.Chunk.Code[Frame.Ip++];
    private int ReadShort() => (ReadByte() << 8) | ReadByte();
    private object? ReadConstant() => Frame.Chunk.Constants[ReadShort()];
    private string ReadName() => (string)ReadConstant()!;

    private ForgeRuntimeError Error(string message)
    {
        var frame = Frame;
        var line = frame.Ip > 0 ? frame.Chunk.Lines[Math.Min(frame.Ip - 1, frame.Chunk.Count - 1)] : 1;
        return new ForgeRuntimeError(message, line);
    }

    // ---- calls & upvalues ----

    private void CallValue(object? callee, int argCount)
    {
        switch (callee)
        {
            case ForgeClosure closure:
                Call(closure, argCount);
                break;
            case NativeFunction native:
            {
                if (argCount < native.MinArity || (native.MaxArity >= 0 && argCount > native.MaxArity))
                    throw Error($"{native.Name} expects {DescribeArity(native)} argument(s) but got {argCount}");
                var args = new object?[argCount];
                for (var i = argCount - 1; i >= 0; i--) args[i] = Pop();
                Pop(); // the native itself
                object? result;
                try { result = native.Body(Output, args); }
                catch (ForgeRuntimeError ex) { throw Error(ex.Message); }
                Push(result);
                break;
            }
            default:
                throw Error($"can only call functions, not {Values.TypeName(callee)}");
        }
    }

    private static string DescribeArity(NativeFunction native) =>
        native.MaxArity < 0 ? $"at least {native.MinArity}"
        : native.MinArity == native.MaxArity ? native.MinArity.ToString()
        : $"{native.MinArity}-{native.MaxArity}";

    private void Call(ForgeClosure closure, int argCount)
    {
        if (argCount != closure.Function.Arity)
            throw Error($"{closure.Function.Name} expects {closure.Function.Arity} argument(s) but got {argCount}");
        if (_frames.Count >= MaxFrames) throw Error("call stack overflow (recursion too deep?)");
        _frames.Add(new CallFrame
        {
            Closure = closure,
            Ip = 0,
            Slots = _stack.Count - argCount - 1,
        });
    }

    private Upvalue CaptureUpvalue(int stackIndex)
    {
        Upvalue? previous = null;
        var current = _openUpvalues;
        while (current is not null && current.StackIndex > stackIndex)
        {
            previous = current;
            current = current.Next;
        }
        if (current is not null && current.StackIndex == stackIndex) return current;

        var created = new Upvalue(stackIndex) { Next = current };
        if (previous is null) _openUpvalues = created;
        else previous.Next = created;
        return created;
    }

    private void CloseUpvalues(int lastIndex)
    {
        while (_openUpvalues is not null && _openUpvalues.StackIndex >= lastIndex)
        {
            var upvalue = _openUpvalues;
            upvalue.Closed = _stack[upvalue.StackIndex];
            upvalue.IsClosed = true;
            _openUpvalues = upvalue.Next;
            upvalue.Next = null;
        }
    }

    // ---- main loop ----

    private void Run()
    {
        while (true)
        {
            var op = (OpCode)ReadByte();
            switch (op)
            {
                case OpCode.Constant: Push(ReadConstant()); break;
                case OpCode.Nil: Push(null); break;
                case OpCode.True: Push(true); break;
                case OpCode.False: Push(false); break;
                case OpCode.Pop: Pop(); break;
                case OpCode.Dup2:
                {
                    var b = Peek(0);
                    var a = Peek(1);
                    Push(a); Push(b);
                    break;
                }
                case OpCode.GetLocal: Push(_stack[Frame.Slots + ReadByte()]); break;
                case OpCode.SetLocal: _stack[Frame.Slots + ReadByte()] = Peek(); break;
                case OpCode.GetGlobal:
                {
                    var name = ReadName();
                    if (!Globals.TryGetValue(name, out var value))
                        throw Error($"undefined variable '{name}'");
                    Push(value);
                    break;
                }
                case OpCode.SetGlobal:
                {
                    var name = ReadName();
                    if (!Globals.ContainsKey(name))
                        throw Error($"undefined variable '{name}'");
                    Globals[name] = Peek();
                    break;
                }
                case OpCode.DefineGlobal: Globals[ReadName()] = Pop(); break;
                case OpCode.GetUpvalue:
                {
                    var upvalue = Frame.Closure.Upvalues[ReadByte()];
                    Push(upvalue.IsClosed ? upvalue.Closed : _stack[upvalue.StackIndex]);
                    break;
                }
                case OpCode.SetUpvalue:
                {
                    var upvalue = Frame.Closure.Upvalues[ReadByte()];
                    if (upvalue.IsClosed) upvalue.Closed = Peek();
                    else _stack[upvalue.StackIndex] = Peek();
                    break;
                }
                case OpCode.Equal:
                {
                    var b = Pop(); var a = Pop();
                    Push(Values.AreEqual(a, b));
                    break;
                }
                case OpCode.Greater: BinaryCompare((a, b) => a > b, (a, b) => string.CompareOrdinal(a, b) > 0); break;
                case OpCode.Less: BinaryCompare((a, b) => a < b, (a, b) => string.CompareOrdinal(a, b) < 0); break;
                case OpCode.Add: Add(); break;
                case OpCode.Subtract: BinaryNumber((a, b) => a - b, "-"); break;
                case OpCode.Multiply: BinaryNumber((a, b) => a * b, "*"); break;
                case OpCode.Divide:
                    BinaryNumber((a, b) => b == 0 ? throw Error("division by zero") : a / b, "/");
                    break;
                case OpCode.Modulo:
                    BinaryNumber((a, b) => b == 0 ? throw Error("modulo by zero") : a % b, "%");
                    break;
                case OpCode.Not: Push(!Values.IsTruthy(Pop())); break;
                case OpCode.Negate:
                {
                    if (Peek() is not double number)
                        throw Error($"operand of '-' must be a number, not {Values.TypeName(Peek())}");
                    Pop(); Push(-number);
                    break;
                }
                case OpCode.Jump:
                {
                    var offset = ReadShort();
                    Frame.Ip += offset;
                    break;
                }
                case OpCode.JumpIfFalse:
                {
                    var offset = ReadShort();
                    if (!Values.IsTruthy(Peek())) Frame.Ip += offset;
                    break;
                }
                case OpCode.Loop:
                {
                    var offset = ReadShort();
                    Frame.Ip -= offset;
                    break;
                }
                case OpCode.Call:
                {
                    var argCount = ReadByte();
                    CallValue(Peek(argCount), argCount);
                    break;
                }
                case OpCode.Closure:
                {
                    var function = (CompiledFunction)ReadConstant()!;
                    var closure = new ForgeClosure(function);
                    for (var i = 0; i < function.UpvalueCount; i++)
                    {
                        var isLocal = ReadByte() == 1;
                        var index = ReadByte();
                        closure.Upvalues[i] = isLocal
                            ? CaptureUpvalue(Frame.Slots + index)
                            : Frame.Closure.Upvalues[index];
                    }
                    Push(closure);
                    break;
                }
                case OpCode.CloseUpvalue:
                    CloseUpvalues(_stack.Count - 1);
                    Pop();
                    break;
                case OpCode.Return:
                {
                    var result = Pop();
                    var frame = Frame;
                    CloseUpvalues(frame.Slots);
                    _frames.RemoveAt(_frames.Count - 1);
                    if (_frames.Count == 0)
                    {
                        Pop(); // the script closure
                        return;
                    }
                    _stack.RemoveRange(frame.Slots, _stack.Count - frame.Slots);
                    Push(result);
                    break;
                }
                case OpCode.Array:
                {
                    var count = ReadShort();
                    var array = new ForgeArray();
                    for (var i = _stack.Count - count; i < _stack.Count; i++)
                        array.Items.Add(_stack[i]);
                    _stack.RemoveRange(_stack.Count - count, count);
                    Push(array);
                    break;
                }
                case OpCode.Map:
                {
                    var count = ReadShort();
                    var map = new ForgeMap();
                    for (var i = _stack.Count - count * 2; i < _stack.Count; i += 2)
                        map.Entries[(string)_stack[i]!] = _stack[i + 1];
                    _stack.RemoveRange(_stack.Count - count * 2, count * 2);
                    Push(map);
                    break;
                }
                case OpCode.Index:
                {
                    var index = Pop();
                    var target = Pop();
                    Push(Index(target, index));
                    break;
                }
                case OpCode.IndexSet:
                {
                    var value = Pop();
                    var index = Pop();
                    var target = Pop();
                    IndexSet(target, index, value);
                    Push(value);
                    break;
                }
                default:
                    throw Error($"unknown opcode {op}");
            }
        }
    }

    private void Add()
    {
        var b = Pop(); var a = Pop();
        switch (a, b)
        {
            case (double da, double db): Push(da + db); break;
            case (string, _) or (_, string): Push(Values.Stringify(a) + Values.Stringify(b)); break;
            case (ForgeArray aa, ForgeArray ab):
                Push(new ForgeArray(aa.Items.Concat(ab.Items)));
                break;
            default:
                throw Error($"operands of '+' must be numbers, strings, or arrays, not {Values.TypeName(a)} and {Values.TypeName(b)}");
        }
    }

    private void BinaryNumber(Func<double, double, double> operation, string symbol)
    {
        var b = Pop(); var a = Pop();
        if (a is not double da || b is not double db)
            throw Error($"operands of '{symbol}' must be numbers, not {Values.TypeName(a)} and {Values.TypeName(b)}");
        Push(operation(da, db));
    }

    private void BinaryCompare(Func<double, double, bool> numbers, Func<string, string, bool> strings)
    {
        var b = Pop(); var a = Pop();
        switch (a, b)
        {
            case (double da, double db): Push(numbers(da, db)); break;
            case (string sa, string sb): Push(strings(sa, sb)); break;
            default:
                throw Error($"cannot compare {Values.TypeName(a)} and {Values.TypeName(b)}");
        }
    }

    private object? Index(object? target, object? index)
    {
        switch (target)
        {
            case ForgeArray array:
            {
                var i = NormalizeIndex(index, array.Items.Count, "array");
                return array.Items[i];
            }
            case string text:
            {
                var i = NormalizeIndex(index, text.Length, "string");
                return text[i].ToString();
            }
            case ForgeMap map:
            {
                if (index is not string key)
                    throw Error($"map index must be a string, not {Values.TypeName(index)}");
                return map.Entries.GetValueOrDefault(key);
            }
            default:
                throw Error($"cannot index {Values.TypeName(target)}");
        }
    }

    private void IndexSet(object? target, object? index, object? value)
    {
        switch (target)
        {
            case ForgeArray array:
                array.Items[NormalizeIndex(index, array.Items.Count, "array")] = value;
                break;
            case ForgeMap map:
                if (index is not string key)
                    throw Error($"map index must be a string, not {Values.TypeName(index)}");
                map.Entries[key] = value;
                break;
            default:
                throw Error($"cannot assign into {Values.TypeName(target)}");
        }
    }

    private int NormalizeIndex(object? index, int length, string what)
    {
        if (index is not double d || d != Math.Truncate(d))
            throw Error($"{what} index must be an integer, not {Values.Stringify(index)}");
        var i = (int)d;
        if (i < 0) i += length; // negative indexes count from the end
        if (i < 0 || i >= length)
            throw Error($"{what} index {(int)d} out of range (length {length})");
        return i;
    }
}
