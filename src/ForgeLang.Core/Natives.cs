using System.Globalization;

namespace ForgeLang.Core;

/// <summary>The built-in library. Natives receive the VM's output writer so
/// print() can be captured in tests and embedded hosts.</summary>
public static class Natives
{
    private static ForgeRuntimeError Error(string message) => new(message);

    private static double Number(object? value, string fn) =>
        value is double d ? d : throw Error($"{fn} expects a number, not {Values.TypeName(value)}");

    public static IEnumerable<NativeFunction> All()
    {
        yield return new NativeFunction("print", 0, -1, (output, args) =>
        {
            output.WriteLine(string.Join(" ", args.Select(Values.Stringify)));
            return null;
        });
        yield return new NativeFunction("clock", 0, 0, (_, _) =>
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
        yield return new NativeFunction("len", 1, 1, (_, args) => args[0] switch
        {
            string s => (double)s.Length,
            ForgeArray a => (double)a.Items.Count,
            ForgeMap m => (double)m.Entries.Count,
            _ => throw Error($"len expects a string, array, or map, not {Values.TypeName(args[0])}"),
        });
        yield return new NativeFunction("type", 1, 1, (_, args) => Values.TypeName(args[0]));
        yield return new NativeFunction("str", 1, 1, (_, args) => Values.Stringify(args[0]));
        yield return new NativeFunction("num", 1, 1, (_, args) => args[0] switch
        {
            double d => d,
            bool b => b ? 1.0 : 0.0,
            string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            string s => throw Error($"num cannot parse '{s}'"),
            _ => throw Error($"num expects a string or number, not {Values.TypeName(args[0])}"),
        });
        yield return new NativeFunction("push", 2, 2, (_, args) =>
        {
            if (args[0] is not ForgeArray array)
                throw Error($"push expects an array, not {Values.TypeName(args[0])}");
            array.Items.Add(args[1]);
            return array;
        });
        yield return new NativeFunction("pop", 1, 1, (_, args) =>
        {
            if (args[0] is not ForgeArray array)
                throw Error($"pop expects an array, not {Values.TypeName(args[0])}");
            if (array.Items.Count == 0) throw Error("pop from empty array");
            var value = array.Items[^1];
            array.Items.RemoveAt(array.Items.Count - 1);
            return value;
        });
        yield return new NativeFunction("keys", 1, 1, (_, args) =>
        {
            if (args[0] is not ForgeMap map)
                throw Error($"keys expects a map, not {Values.TypeName(args[0])}");
            return new ForgeArray(map.Entries.Keys.OrderBy(k => k, StringComparer.Ordinal).Cast<object?>());
        });
        yield return new NativeFunction("has", 2, 2, (_, args) =>
        {
            if (args[0] is not ForgeMap map)
                throw Error($"has expects a map, not {Values.TypeName(args[0])}");
            if (args[1] is not string key)
                throw Error($"has expects a string key, not {Values.TypeName(args[1])}");
            return map.Entries.ContainsKey(key);
        });
        yield return new NativeFunction("assert", 1, 2, (_, args) =>
        {
            if (!Values.IsTruthy(args[0]))
                throw Error(args.Length > 1 ? Values.Stringify(args[1]) : "assertion failed");
            return null;
        });

        foreach (var (name, fn) in new (string, Func<double, double>)[]
        {
            ("floor", Math.Floor), ("ceil", Math.Ceiling), ("abs", Math.Abs),
            ("sqrt", Math.Sqrt), ("round", Math.Round),
        })
        {
            var captured = fn;
            var label = name;
            yield return new NativeFunction(label, 1, 1, (_, args) => captured(Number(args[0], label)));
        }
        yield return new NativeFunction("pow", 2, 2, (_, args) =>
            Math.Pow(Number(args[0], "pow"), Number(args[1], "pow")));
        yield return new NativeFunction("min", 1, -1, (_, args) =>
            args.Select(a => Number(a, "min")).Min());
        yield return new NativeFunction("max", 1, -1, (_, args) =>
            args.Select(a => Number(a, "max")).Max());
    }
}
