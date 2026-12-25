using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A .NET <c>out</c> of a Mist enum, which writes the bare enum where Mist's <c>ref</c> argument is the optional one.
/// .NET leaves zero bits when it has nothing to give, and those bits read as a value, so a call that answers false having
/// left them makes the location absent. A call that answers anything else always leaves a value.
/// </summary>
internal static class ClrOutEnums
{
    [ThreadStatic]
    private static bool used;

    [ThreadStatic]
    private static Dictionary<Expression, string>? slots;

    public static bool Used()
    {
        return used;
    }

    public static void Reset()
    {
        used = false;
        slots = new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
    }

    public static bool Fills(Parameter parameter, Expression argument)
    {
        return parameter.ClrLeavesNull && parameter.Modifier.Direction == ByRefDirection.Out && Written(argument) is not null;
    }

    public static IReadOnlyList<Expression> Unsettled(InvocationExpression call)
    {
        if(call.Method is not { } method || call.Parameters is not { } parameters || !AnswersBool(method.ReturnType))
        {
            return [];
        }

        return [.. parameters.Zip(call.Arguments).Where(pair => Fills(pair.First, pair.Second) && slots?.ContainsKey(pair.Second) != true).Select(pair => pair.Second)];
    }

    public static string Settling(IReadOnlyList<Expression> arguments, Func<string> call)
    {
        used = true;
        var held = slots ??= new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
        var names = arguments.Select(argument => (Argument: argument, Name: BodyEmitter.TemporaryName())).ToList();

        foreach(var (argument, name) in names)
        {
            held.Add(argument, name);
        }

        try
        {
            return names.Aggregate(call(), (text, slot) =>
                $"{TypeNames.Of("MistOut")}.Settle({TypeNames.Of("MistOut")}.Open<{TypeNameEmitter.Emit(Written(slot.Argument)!)}>(out var {slot.Name}), {text}, {slot.Name})");
        }
        finally
        {
            foreach(var (argument, _) in names)
            {
                _ = held.Remove(argument);
            }
        }
    }

    public static string Location(Expression argument, string location)
    {
        used = true;
        return slots?.GetValueOrDefault(argument) is { } slot
            ? $"{TypeNames.Of("MistOut")}.Into(ref {location}, ref {slot})"
            : $"{TypeNames.Of("MistOut")}.Into(ref {location})";
    }

    public static void Emit(CSharpWriter writer)
    {
        var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
        var nullable = TypeNames.Of("System.Nullable");
        var comparer = TypeNames.Of("System.Collections.Generic.EqualityComparer");
        var generated = $"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]";
        writer.WriteLine(generated);
        writer.WriteLine("internal ref struct MistOutSlot<T> where T : struct");

        using(writer.Block())
        {
            writer.WriteLine("public ref T? Location;");
            writer.WriteLine("public T Written;");
        }

        writer.WriteBlankLine();
        writer.WriteLine(generated);
        writer.WriteLine("internal static class MistOut");

        using(writer.Block())
        {
            writer.WriteLine("public static bool Open<T>(out MistOutSlot<T> slot) where T : struct");
            using(writer.Block())
            {
                writer.WriteLine("slot = default;");
                writer.WriteLine("return true;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref T Into<T>(scoped ref T? location) where T : struct");
            using(writer.Block())
            {
                writer.WriteLine("location = default(T);");
                writer.WriteLine($"return ref {unsafeType}.AsRef(in {nullable}.GetValueRefOrDefaultRef(in {unsafeType}.AsRef(in location)));");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref T Into<T>(scoped ref T? location, scoped ref MistOutSlot<T> slot) where T : struct");
            using(writer.Block())
            {
                writer.WriteLine($"slot.Location = ref {unsafeType}.AsRef(in location);");
                writer.WriteLine($"return ref {unsafeType}.AsRef(in slot.Written);");
            }

            foreach(var answer in new[] { "bool", "bool?" })
            {
                writer.WriteBlankLine();
                writer.WriteLine($"public static {answer} Settle<T>(bool opened, {answer} answer, scoped MistOutSlot<T> slot) where T : struct");
                using(writer.Block())
                {
                    writer.WriteLine($"if (!{unsafeType}.IsNullRef(ref slot.Location))");
                    using(writer.Block())
                    {
                        writer.WriteLine($"slot.Location = answer == false && {comparer}<T>.Default.Equals(slot.Written, default) ? null : slot.Written;");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine("return answer;");
                }
            }
        }
    }

    private static bool AnswersBool(IMistType type)
    {
        var answered = OptionalUnion.InnerType(type) ?? type;
        return answered.FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName;
    }

    private static IMistType? Written(Expression argument)
    {
        return OptionalUnion.InnerType(BodyEmitter.Unaliased(TypeNameEmitter.Closed(argument.Type))) is { } inner && EnumClosings.IsStoredInPlace(inner)
            ? inner
            : null;
    }
}