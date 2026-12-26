using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// CLR code cannot carry construction state, and may keep a reference, pass it on at another position or pass it on more
/// than once. What a Mist call passes to it is therefore stated on the reference itself: a transfer lets the first
/// Mist parameter that receives it from CLR code take the release, and an alias lets none.
/// </summary>
internal static partial class ConstructionLowering
{
    public static bool EntersClr(Method? callee)
    {
        return callee is { DeclaringType: MemberType { Assembly.Kind: MistAssemblyKind.Ambient } } or { Modifiers.IsIntrinsic: true }
            || (callee is not null && NativeSlotFills.Fills(callee));
    }

    public static bool ReceivesFromClr(Method method)
    {
        return NativeSlotFills.Fills(method) && method.ParametersList.Any(ReceivedFromClr);
    }

    private static bool ReceivedFromClr(Parameter parameter)
    {
        return !parameter.Modifier.IsRef && PassesAliases(parameter.Type);
    }

    public static bool ReceivesIndex(Indexer indexer)
    {
        return indexer.ParametersList.Exists(parameter => IndexHandoffs.Receives(parameter) && PassesAliases(parameter.Type));
    }

    public static bool StatesIndex(IndexExpression index)
    {
        return IndexHandoffs.ParameterOf(index) is { } parameter && PassesAliases(index.ParameterType ?? parameter.Type);
    }

    /// <summary>
    /// A query's parameter names a value its source still holds, so an accessor inside the query only borrows it.
    /// </summary>
    public static bool LendsQueryInput(IndexExpression index)
    {
        return Operands.Unwrapped(index.Index) is LocalReferenceExpression { Local.Parameter: null };
    }

    public static void DeclareReceived(IReadOnlyList<Parameter> parameters, string call, CSharpWriter writer)
    {
        writer.WriteLine($"var {call} = {Runtime()}.Receive();");
        for(var index = 0; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
            if(ReceivedFromClr(parameter))
            {
                var flag = "ǀconstructed_" + BodyEmitter.TemporaryName();
                (locals ??= new Dictionary<object, string>(ReferenceEqualityComparer.Instance))[parameter] = flag;
                writer.WriteLine($"var {flag} = {call}.{HeldArgument(parameter, index)};");
            }
        }
    }

    private static string HeldArgument(Parameter parameter, int index)
    {
        return HeldArgument(parameter.Type, IdentifierSpelling.Of(parameter.Name), index);
    }

    private static string HeldArgument(IMistType type, string name, int index)
    {
        return PassesAliases(type)
            ? $"HasArgument({index}, {PayloadOf(type, name)})"
            : $"HasArgument({index})";
    }

    private static void EmitClrPasses(CSharpWriter writer)
    {
        var valueType = TypeNames.Of("System.ValueType");
        writer.WriteLine("private enum Caller { Unstated, Mist, Clr }");
        writer.WriteLine($"private static readonly {TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable")}<object, object> lent = new();");
        writer.WriteLine("public static (T Value, State Constructed) PassToClr<T>((T Value, State Constructed) passed) => PassToClr(passed, static value => value);");
        writer.WriteLine($"public static (T Value, State Constructed) PassToClr<T>((T Value, State Constructed) passed, {TypeNames.Of("System.Func")}<T, object?> payload)");
        using(writer.Block())
        {
            writer.WriteLine("var reference = payload(passed.Value);");
            writer.WriteLine($"if (reference is null or {valueType}) {{ return passed; }}");
            writer.WriteLine("if (passed.Constructed) { lent.Remove(reference); }");
            writer.WriteLine("else { lent.AddOrUpdate(reference, reference); }");
            writer.WriteLine("return passed;");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static (T Value, State Constructed) ReadFromClr<T>(T value) => Read(value, TakesFromClr(value));");
        writer.WriteLine($"public static (T Value, State Constructed) ReadFromClr<T>(T value, {TypeNames.Of("System.Func")}<T, object?> payload) => Read(value, TakesFromClr(payload(value)));");
        writer.WriteLine($"private static bool TakesFromClr(object? reference) => reference is null or {valueType} || lent.TryAdd(reference, reference);");
    }
}