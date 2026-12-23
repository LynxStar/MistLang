using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The construction factories and default witnesses array storage writes into its elements where the runtime type
/// does not say which closing they build (<see cref="ZeroedFactories.Refused"/>). C# compares the hidden field with
/// the declared ones, so two elements of one closing must hold one delegate wherever they were made: it is kept
/// under the factory's own text and the values its closing carries, for as long as some element holds it.
/// </summary>
internal static class HeldFactories
{
    private const string TypeName = "MistHeldFactory";

    private const string Key = "__k";

    [ThreadStatic]
    private static Dictionary<string, int>? numbers;

    public static bool Used => numbers?.Count > 0;

    public static void Reset()
    {
        numbers = null;
    }

    public static string Of(FactorySupply supply)
    {
        var (text, values) = BodyEmitter.FromKey(supply.Named, index => $"{Key}.Item{index + 2}", supply.Render);
        numbers ??= new Dictionary<string, int>(StringComparer.Ordinal);
        var kept = $"{supply.Delegate} {text}";

        if(!numbers.TryGetValue(kept, out var number))
        {
            number = numbers.Count;
            numbers.Add(kept, number);
        }

        var key = values.Count == 0 ? $"{number}" : $"({number}, {string.Join(", ", values)})";
        return $"{TypeNames.Of(TypeName)}<{supply.Delegate}>.Of({key}, static {Key} => {text})";
    }

    public static void Emit(CSharpWriter writer)
    {
        var dictionary = TypeNames.Of("System.Collections.Generic.Dictionary");
        var reference = TypeNames.Of("System.WeakReference");

        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal static class {TypeName}<T> where T : class");
        using(writer.Block())
        {
            writer.WriteLine($"public static T Of<TKey>(TKey key, {TypeNames.Of("System.Func")}<TKey, T> build) where TKey : notnull");
            using(writer.Block())
            {
                writer.WriteLine("lock(Held<TKey>.Factories)");
                using(writer.Block())
                {
                    writer.WriteLine("if(Held<TKey>.Factories.TryGetValue(key, out var held) && held.TryGetTarget(out var factory))");
                    using(writer.Block())
                    {
                        writer.WriteLine("return factory;");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine("if(Held<TKey>.Factories.Count >= Held<TKey>.Limit)");
                    using(writer.Block())
                    {
                        writer.WriteLine("Held<TKey>.Sweep();");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine("factory = build(key);");
                    writer.WriteLine($"Held<TKey>.Factories[key] = new {reference}<T>(factory);");
                    writer.WriteLine("return factory;");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine("private static class Held<TKey> where TKey : notnull");
            using(writer.Block())
            {
                writer.WriteLine($"public static readonly {dictionary}<TKey, {reference}<T>> Factories = new();");
                writer.WriteLine("public static int Limit = 64;");
                writer.WriteBlankLine();
                writer.WriteLine("public static void Sweep()");
                using(writer.Block())
                {
                    writer.WriteLine("foreach(var (key, held) in Factories)");
                    using(writer.Block())
                    {
                        writer.WriteLine("if(!held.TryGetTarget(out _))");
                        using(writer.Block())
                        {
                            writer.WriteLine("Factories.Remove(key);");
                        }
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine($"Limit = {TypeNames.Of("System.Math")}.Max(64, Factories.Count * 2);");
                }
            }
        }
    }
}