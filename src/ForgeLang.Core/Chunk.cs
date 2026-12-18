namespace ForgeLang.Core;

/// <summary>
/// Stack-machine instruction set. Operand widths: Constant/GetGlobal/
/// SetGlobal/DefineGlobal/Closure/Array/Map take a 16-bit operand;
/// GetLocal/SetLocal/GetUpvalue/SetUpvalue/Call take one byte; jumps take a
/// 16-bit offset; Closure is followed by two bytes per captured upvalue.
/// </summary>
public enum OpCode : byte
{
    Constant, Nil, True, False, Pop, Dup2,
    GetLocal, SetLocal, GetGlobal, SetGlobal, DefineGlobal,
    GetUpvalue, SetUpvalue,
    Equal, Greater, Less, Add, Subtract, Multiply, Divide, Modulo,
    Not, Negate,
    Jump, JumpIfFalse, Loop,
    Call, Closure, CloseUpvalue, Return,
    Array, Map, Index, IndexSet,
}

/// <summary>A bytecode chunk: code, constant pool, and a line per byte.</summary>
public sealed class Chunk
{
    public List<byte> Code { get; } = new();
    public List<object?> Constants { get; } = new();
    public List<int> Lines { get; } = new();

    public int Count => Code.Count;

    public void Write(OpCode op, int line) => Write((byte)op, line);

    public void Write(byte b, int line)
    {
        Code.Add(b);
        Lines.Add(line);
    }

    public void WriteShort(int value, int line)
    {
        Write((byte)((value >> 8) & 0xff), line);
        Write((byte)(value & 0xff), line);
    }

    public int AddConstant(object? value)
    {
        // Intern strings and numbers so repeated literals share a slot.
        for (var i = 0; i < Constants.Count; i++)
        {
            if (Constants[i] is string s && value is string v && s == v) return i;
            if (Constants[i] is double d && value is double n && d.Equals(n)) return i;
        }
        Constants.Add(value);
        return Constants.Count - 1;
    }
}
