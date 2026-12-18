using System.Text;

namespace ForgeLang.Core;

/// <summary>Human-readable bytecode listing, recursing into nested functions.</summary>
public static class Disassembler
{
    public static string Disassemble(CompiledFunction function)
    {
        var sb = new StringBuilder();
        DisassembleInto(function, sb, new HashSet<CompiledFunction>());
        return sb.ToString();
    }

    private static void DisassembleInto(CompiledFunction function, StringBuilder sb, HashSet<CompiledFunction> seen)
    {
        if (!seen.Add(function)) return;
        sb.AppendLine($"== {function.Name} (arity {function.Arity}, upvalues {function.UpvalueCount}) ==");
        var chunk = function.Chunk;
        var nested = new List<CompiledFunction>();
        var offset = 0;
        var lastLine = -1;
        while (offset < chunk.Count)
        {
            var line = chunk.Lines[offset];
            sb.Append($"{offset:0000} {(line == lastLine ? "   |" : line.ToString().PadLeft(4))} ");
            lastLine = line;
            offset = Instruction(chunk, offset, sb, nested);
        }
        foreach (var inner in nested)
        {
            sb.AppendLine();
            DisassembleInto(inner, sb, seen);
        }
    }

    private static int ReadShort(Chunk chunk, int offset) =>
        (chunk.Code[offset] << 8) | chunk.Code[offset + 1];

    private static int Instruction(Chunk chunk, int offset, StringBuilder sb, List<CompiledFunction> nested)
    {
        var op = (OpCode)chunk.Code[offset];
        switch (op)
        {
            case OpCode.Constant:
            case OpCode.GetGlobal:
            case OpCode.SetGlobal:
            case OpCode.DefineGlobal:
            {
                var index = ReadShort(chunk, offset + 1);
                sb.AppendLine($"{op,-16} {index,4} '{Values.Preview(chunk.Constants[index])}'");
                return offset + 3;
            }
            case OpCode.Closure:
            {
                var index = ReadShort(chunk, offset + 1);
                var function = (CompiledFunction)chunk.Constants[index]!;
                nested.Add(function);
                sb.AppendLine($"{op,-16} {index,4} {function}");
                var next = offset + 3;
                for (var i = 0; i < function.UpvalueCount; i++)
                {
                    var isLocal = chunk.Code[next] == 1;
                    var slot = chunk.Code[next + 1];
                    sb.AppendLine($"     |                 upvalue {i}: {(isLocal ? "local" : "upvalue")} {slot}");
                    next += 2;
                }
                return next;
            }
            case OpCode.GetLocal:
            case OpCode.SetLocal:
            case OpCode.GetUpvalue:
            case OpCode.SetUpvalue:
            case OpCode.Call:
                sb.AppendLine($"{op,-16} {chunk.Code[offset + 1],4}");
                return offset + 2;
            case OpCode.Jump:
            case OpCode.JumpIfFalse:
            {
                var jump = ReadShort(chunk, offset + 1);
                sb.AppendLine($"{op,-16} {offset,4} -> {offset + 3 + jump}");
                return offset + 3;
            }
            case OpCode.Loop:
            {
                var jump = ReadShort(chunk, offset + 1);
                sb.AppendLine($"{op,-16} {offset,4} -> {offset + 3 - jump}");
                return offset + 3;
            }
            case OpCode.Array:
            case OpCode.Map:
                sb.AppendLine($"{op,-16} {ReadShort(chunk, offset + 1),4}");
                return offset + 3;
            default:
                sb.AppendLine(op.ToString());
                return offset + 1;
        }
    }
}
