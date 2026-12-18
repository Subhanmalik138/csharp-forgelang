using System.Globalization;
using System.Text;

namespace ForgeLang.Core;

/// <summary>
/// Forge values are plain CLR objects: null (nil), bool, double, string,
/// <see cref="ForgeArray"/>, <see cref="ForgeMap"/>, <see cref="ForgeClosure"/>,
/// and <see cref="NativeFunction"/>.
/// </summary>
public sealed class ForgeArray
{
    public List<object?> Items { get; } = new();
    public ForgeArray() { }
    public ForgeArray(IEnumerable<object?> items) => Items.AddRange(items);
}

public sealed class ForgeMap
{
    public Dictionary<string, object?> Entries { get; } = new();
}

/// <summary>A compiled function: bytecode plus metadata. Immutable after compile.</summary>
public sealed class CompiledFunction
{
    public string Name { get; set; } = "<script>";
    public int Arity { get; set; }
    public int UpvalueCount { get; set; }
    public Chunk Chunk { get; } = new();
    public override string ToString() => $"<fn {Name}>";
}

/// <summary>A function value: code plus the upvalues it captured.</summary>
public sealed class ForgeClosure
{
    public CompiledFunction Function { get; }
    public Upvalue[] Upvalues { get; }

    public ForgeClosure(CompiledFunction function)
    {
        Function = function;
        Upvalues = new Upvalue[function.UpvalueCount];
    }

    public override string ToString() => Function.ToString();
}

/// <summary>
/// A captured variable. While open it points at a VM stack slot; when the
/// owning scope exits it is closed over a heap copy so closures outlive it.
/// </summary>
public sealed class Upvalue
{
    public int StackIndex { get; set; }   // valid while open
    public object? Closed { get; set; }   // valid once closed
    public bool IsClosed { get; set; }
    public Upvalue? Next { get; set; }    // open-upvalue list, sorted by index desc

    public Upvalue(int stackIndex) => StackIndex = stackIndex;
}

public sealed class NativeFunction
{
    public string Name { get; }
    public int MinArity { get; }
    public int MaxArity { get; } // -1 = variadic
    public Func<TextWriter, object?[], object?> Body { get; }

    public NativeFunction(string name, int minArity, int maxArity, Func<TextWriter, object?[], object?> body)
    {
        Name = name;
        MinArity = minArity;
        MaxArity = maxArity;
        Body = body;
    }

    public override string ToString() => $"<native {Name}>";
}

public static class Values
{
    public static bool IsTruthy(object? value) => value switch
    {
        null => false,
        bool b => b,
        _ => true, // 0 and "" are truthy, by design
    };

    public static bool AreEqual(object? a, object? b)
    {
        if (a is double da && b is double db) return da.Equals(db);
        if (a is string sa && b is string sb) return sa == sb;
        return ReferenceEquals(a, b) || (a?.Equals(b) ?? b is null);
    }

    public static string TypeName(object? value) => value switch
    {
        null => "nil",
        bool => "bool",
        double => "number",
        string => "string",
        ForgeArray => "array",
        ForgeMap => "map",
        ForgeClosure => "function",
        NativeFunction => "function",
        _ => "unknown",
    };

    public static string Stringify(object? value) => Stringify(value, new HashSet<object>(ReferenceEqualityComparer.Instance));

    private static string Stringify(object? value, HashSet<object> seen)
    {
        switch (value)
        {
            case null: return "nil";
            case bool b: return b ? "true" : "false";
            case double d: return FormatNumber(d);
            case string s: return s;
            case ForgeArray array:
                if (!seen.Add(array)) return "[...]";
                var items = string.Join(", ", array.Items.Select(i => Quote(i, seen)));
                seen.Remove(array);
                return "[" + items + "]";
            case ForgeMap map:
                if (!seen.Add(map)) return "{...}";
                var pairs = string.Join(", ", map.Entries
                    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => $"{kv.Key}: {Quote(kv.Value, seen)}"));
                seen.Remove(map);
                return "{" + pairs + "}";
            default: return value.ToString() ?? "nil";
        }
    }

    private static string Quote(object? value, HashSet<object> seen) =>
        value is string s ? "\"" + s + "\"" : Stringify(value, seen);

    public static string FormatNumber(double d)
    {
        if (double.IsNaN(d)) return "NaN";
        if (double.IsPositiveInfinity(d)) return "Infinity";
        if (double.IsNegativeInfinity(d)) return "-Infinity";
        if (d == Math.Truncate(d) && Math.Abs(d) < 1e15)
            return ((long)d).ToString(CultureInfo.InvariantCulture);
        return d.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>Short preview of a constant for the disassembler.</summary>
    public static string Preview(object? value)
    {
        var text = value is string s ? "\"" + s + "\"" : Stringify(value);
        var sb = new StringBuilder();
        foreach (var c in text)
        {
            sb.Append(c switch { '\n' => "\\n", '\t' => "\\t", '\r' => "\\r", _ => c.ToString() });
            if (sb.Length > 48) { sb.Append("..."); break; }
        }
        return sb.ToString();
    }
}
