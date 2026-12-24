using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The construction factories and default witnesses array storage writes into its elements where the runtime type
/// does not say which closing they build (<see cref="ZeroedFactories.Refused"/>). C# compares the hidden field with
/// the declared ones, and an element must still equal every zero whose field is null. Such a factory is therefore
/// marked, on the delegate itself because a body may forward it to another struct, and every struct of a program that
/// writes one keeps its factories in a holder that compares a marked one as the null it stands for. The holder comes
/// after the declared fields, because C# hashes a struct by its first field that is not null. A factory that captures only
/// witnesses telling static storage apart is compared by the place that writes it (<see cref="Apart"/>), so two structs
/// made at one place stay equal as without the witness: a lambda by its method, which an attribute marks at no cost to
/// each creation, and any other factory by a delegate beside it that captures nothing, which C# makes once.
/// </summary>
internal static partial class HeldFactories
{
    private const string TypeName = "MistHeldFactory";

    private const string Placed = "MistPlaced";

    private const string Key = "__k";

    [field: ThreadStatic]
    public static bool Used { get; private set; }

    public static void Reset()
    {
        Used = false;
    }

    public static bool Keeps(ConcreteType declaration)
    {
        return declaration is StructType && (ZeroedFactories.AnyRefused || ZeroedFactories.AnyApart);
    }

    public static void EmitStorage(IEnumerable<(string Type, string Name)> factories, CSharpWriter writer)
    {
        foreach(var (type, name) in factories)
        {
            writer.WriteLine($"private readonly {Holder(type)} {Field(name)};");
            writer.WriteLine($"private readonly {type} {name} => {Field(name)}.Read;");
        }
    }

    public static string Assignment(string type, string name)
    {
        return $"this.{Field(name)} = new {Holder(type)}({name});";
    }

    private static string Holder(string type)
    {
        Used = true;
        return $"{TypeNames.Of(TypeName)}<{type}>";
    }

    private static string Field(string name)
    {
        return $"{name}{SlotAnchors.Stored}";
    }

    public static string Apart(IMistType product, string type, string factory)
    {
        if(!ZeroedFactories.AnyApart || !holds("__closing", "__factory") || holds("__slot", "__default_", "__construct_")
            || SlotSensitivity.MentionsRouted(product)
            || SlotSensitivity.Parameters(product).Any(parameter => ClosingWitnesses.IsWitnessed(parameter) && !ClosingWitnesses.IsPlain(parameter)))
        {
            return factory;
        }

        Used = true;
        return Lambda().IsMatch(factory) ? $"[{TypeNames.Of(Placed)}] {factory}" : $"{TypeNames.Of(TypeName)}.As<{type}>(static () => {{ }}, {factory})";

        bool holds(params string[] names)
        {
            return names.Any(name => factory.Contains(name, StringComparison.Ordinal));
        }
    }

    [GeneratedRegex(@"^\([^()]*\) => ")]
    private static partial Regex Lambda();

    public static string Of(FactorySupply supply)
    {
        Used = true;
        return QueriedValues.Named(supply.Named, delegateType: null, () => SlotReach.Held(supply.Named, FieldReceiver.Emitting, () => Marked(supply)))!;
    }

    private static string Marked(FactorySupply supply)
    {
        var (text, values) = BodyEmitter.FromKey(supply.Named, (index, count) => count == 1 ? Key : $"{Key}.Item{index + 1}", supply.Render);
        var held = $"{TypeNames.Of(TypeName)}.Of";
        var closed = TypeParameterReach.Collect(supply.Named).All(SlotRoutes.IsValueRouted) ? "static " : "";

        return values.Count switch
        {
            0 => $"{held}<{supply.Delegate}>({text})",
            1 => $"{held}({values[0]}, {closed}{Key} => ({supply.Delegate})({text}))",
            _ => $"{held}(({string.Join(", ", values)}), {closed}{Key} => ({supply.Delegate})({text}))",
        };
    }

    public static void Emit(CSharpWriter writer)
    {
        var generated = $"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]";
        var table = $"{TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable")}<object, object>";

        writer.WriteLine(generated);
        writer.WriteLine($"internal readonly struct {TypeName}<T> where T : class");
        using(writer.Block())
        {
            writer.WriteLine($"public {TypeName}(T factory)");
            using(writer.Block())
            {
                writer.WriteLine("Read = factory;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public T Read { get; }");
            writer.WriteBlankLine();
            writer.WriteLine($"private object Compared => {TypeName}.Standing(Read);");
            writer.WriteBlankLine();
            writer.WriteLine($"public override bool Equals(object other) => other is {TypeName}<T> held && object.Equals(Compared, held.Compared);");
            writer.WriteBlankLine();
            writer.WriteLine("public override int GetHashCode() => Compared?.GetHashCode() ?? 0;");
        }

        writer.WriteBlankLine();
        writer.WriteLine(generated);
        writer.WriteLine($"internal sealed class {Placed} : {TypeNames.Of("System.Attribute")} {{ }}");
        writer.WriteBlankLine();
        writer.WriteLine(generated);
        writer.WriteLine($"internal static class {TypeName}");
        using(writer.Block())
        {
            writer.WriteLine($"private static readonly {table} Marked = new();");
            writer.WriteBlankLine();
            writer.WriteLine("public static T Of<T>(T factory) where T : class");
            using(writer.Block())
            {
                writer.WriteLine("Marked.TryAdd(factory, null);");
                writer.WriteLine("return factory;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static T Of<TKey, T>(TKey key, {TypeNames.Of("System.Func")}<TKey, T> build) where T : class => Of(build(key));");
            writer.WriteBlankLine();
            writer.WriteLine($"public static T As<T>({TypeNames.Of("System.Action")} site, T factory) where T : class");
            using(writer.Block())
            {
                writer.WriteLine("Marked.TryAdd(factory, site);");
                writer.WriteLine("return factory;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static object Standing(object factory) => factory is null ? null : Marked.TryGetValue(factory, out var standing) ? standing");
            writer.WriteLine($"    : factory is {TypeNames.Of("System.Delegate")} {{ Method: var place }} && place.IsDefined(typeof({Placed}), false) ? place : factory;");
        }
    }
}