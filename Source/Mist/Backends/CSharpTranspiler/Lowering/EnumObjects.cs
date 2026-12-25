using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The operations C# answers by an object's identity, which an enum stored in place has none of: <c>==</c> between two
/// <c>Object</c> values, and the generic exchanges of <c>Interlocked</c>, which also refuse a struct. Each goes through a
/// helper that tells variants apart by their number. The number is read through an interface, which the enums of a program
/// implement only where one of its bodies asks for such an operation, so the bodies are read before any enum is written.
/// </summary>
internal sealed class EnumObjects : IDisposable
{
    private const string Root = "System.Object";

    [ThreadStatic]
    private static bool used;

    public static bool Used()
    {
        return used;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(SourceBodies.Of(model).Select(root => root.Root));
    }

    public static IDisposable Enter(IEnumerable<object> roots)
    {
        used = roots.SelectMany(BodyWalker.DescendantsAndSelf).Any(node => node is InvocationExpression call ? IsExchange(call.Method) : node is BinaryExpression binary && Compares(binary));
        return new EnumObjects();
    }

    public void Dispose()
    {
        used = false;
    }

    public static string Marker()
    {
        return TypeNames.Of("MistEnum");
    }

    public static bool Compares(BinaryExpression binary)
    {
        return binary.OperatorKind is BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual && IsRoot(binary.Left.Type) && IsRoot(binary.Right.Type);
    }

    public static string Comparison(BinaryExpression binary, string left, string right)
    {
        return $"{(binary.OperatorKind == BinaryOperatorKind.NotEqual ? "!" : "")}{Helper()}.Same({left}, {right})";
    }

    public static string? Exchange(InvocationExpression call)
    {
        return IsExchange(call.Method) && call.Arguments.Count > 0 && MayHoldEnum(call.Arguments[0].Type) ? $"{Helper()}.{call.Method!.Name}" : null;
    }

    public static bool IsRoot(IMistType type)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(type)).FullyQualifiedName == Root;
    }

    public static void Emit(CSharpWriter writer)
    {
        var generated = $"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]";
        writer.WriteLine(generated);
        writer.WriteLine($"internal interface {Marker()}");
        using(writer.Block())
        {
            writer.WriteLine("uint Number { get; }");
        }

        writer.WriteBlankLine();
        writer.WriteLine(generated);
        writer.WriteLine("internal static class MistEnums");
        using(writer.Block())
        {
            writer.WriteLine("private static readonly object Gate = new object();");
            writer.WriteBlankLine();
            writer.WriteLine("private static bool Native(System.Type type) => type.IsEnum && type.Assembly == typeof(MistEnums).Assembly;");
            writer.WriteBlankLine();
            EmitSame(writer);
            writer.WriteBlankLine();
            EmitExchanges(writer);
            writer.WriteBlankLine();
            EmitChange(writer);
        }
    }

    private static void EmitSame(CSharpWriter writer)
    {
        writer.WriteLine("public static bool Same(object? left, object? right)");
        using(writer.Block())
        {
            writer.WriteLine("if (left is System.Enum && Native(left.GetType())) return left.Equals(right);");
            writer.WriteLine($"return ReferenceEquals(left, right) || (left is {Marker()} one && right is {Marker()} other && one.Number == other.Number && left.GetType() == right.GetType());");
        }
    }

    private static void EmitExchanges(CSharpWriter writer)
    {
        var interlocked = TypeNames.Of("System.Threading.Interlocked");

        writer.WriteLine("public static T Exchange<T>(ref T location, T value)");
        using(writer.Block())
        {
            writer.WriteLine($"return InPlace<T>.Holds ? Change(ref location, value, value, true) : {interlocked}.Exchange(ref location, value);");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static T CompareExchange<T>(ref T location, T value, T comparand)");
        using(writer.Block())
        {
            writer.WriteLine("if (InPlace<T>.Holds) return Change(ref location, value, comparand, false);");
            writer.WriteLine($"if (comparand is not {Marker()} && !(comparand is System.Enum && Native(comparand.GetType()))) return {interlocked}.CompareExchange(ref location, value, comparand);");
            writer.WriteLine("while (true)");
            using(writer.Block())
            {
                writer.WriteLine($"var seen = {interlocked}.CompareExchange(ref location, comparand, comparand);");
                writer.WriteLine($"if (!Same(seen, comparand) || ReferenceEquals({interlocked}.CompareExchange(ref location, value, seen), seen)) return seen;");
            }
        }
    }

    private static void EmitChange(CSharpWriter writer)
    {
        var interlocked = TypeNames.Of("System.Threading.Interlocked");
        var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
        var nullable = TypeNames.Of("System.Nullable");

        writer.WriteLine("private static T Change<T>(ref T location, T value, T comparand, bool always)");
        using(writer.Block())
        {
            writer.WriteLine($"if ({unsafeType}.SizeOf<T>() > 8 || {unsafeType}.ByteOffset(ref {unsafeType}.NullRef<T>(), ref location) % {unsafeType}.SizeOf<T>() != 0)");
            using(writer.Block())
            {
                writer.WriteLine("lock (Gate)");
                using(writer.Block())
                {
                    writer.WriteLine("var seen = location;");
                    writer.WriteLine("if (always || Same(seen, comparand)) location = value;");
                    writer.WriteLine("return seen;");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine($"return {unsafeType}.SizeOf<T>() switch");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine("1 => Change<T, byte>(ref location, value, comparand, always),");
            writer.WriteLine("2 => Change<T, ushort>(ref location, value, comparand, always),");
            writer.WriteLine("4 => Change<T, uint>(ref location, value, comparand, always),");
            writer.WriteLine("_ => Change<T, ulong>(ref location, value, comparand, always),");
            writer.Dedent();
            writer.WriteLine("};");
        }

        writer.WriteBlankLine();
        writer.WriteLine("private static T Change<T, TBits>(ref T location, T value, T comparand, bool always) where TBits : struct");
        using(writer.Block())
        {
            writer.WriteLine($"ref var bits = ref {unsafeType}.As<T, TBits>(ref location);");
            writer.WriteLine("while (true)");
            using(writer.Block())
            {
                writer.WriteLine($"var held = {interlocked}.CompareExchange(ref bits, default, default);");
                writer.WriteLine($"var seen = {unsafeType}.BitCast<TBits, T>(held);");
                writer.WriteLine($"if ((!always && !Same(seen, comparand)) || {interlocked}.CompareExchange(ref bits, {unsafeType}.BitCast<T, TBits>(value), held).Equals(held)) return seen;");
            }
        }

        writer.WriteBlankLine();
        writer.WriteLine("private static class InPlace<T>");
        using(writer.Block())
        {
            writer.WriteLine($"private static readonly System.Type Held = {nullable}.GetUnderlyingType(typeof(T)) ?? typeof(T);");
            writer.WriteLine($"public static readonly bool Holds = typeof(T).IsValueType && (Native(Held) || typeof({Marker()}).IsAssignableFrom(Held));");
        }
    }

    private static string Helper()
    {
        return TypeNames.Of("MistEnums");
    }

    private static bool IsExchange(Method? method)
    {
        return method is { Name: "Exchange" or "CompareExchange", DeclaringType.FullyQualifiedName: "System.Threading.Interlocked" }
            && (method.TypeParametersList.Count > 0 || method.ParametersList.Exists(parameter => IsRoot(parameter.Type)));
    }

    private static bool MayHoldEnum(IMistType location)
    {
        var held = BodyEmitter.Unaliased(TypeNameEmitter.Closed(location));
        var present = BodyEmitter.Unaliased(OptionalUnion.InnerType(held) ?? held);
        return EnumClosings.IsStoredInPlace(present) || present is TypeParameter or UnknownType || IsRoot(present);
    }
}