using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Passes a held receiver's release to the answer of its use, see <see cref="YieldedReceivers"/>. A struct answers with a
/// copy, which the runtime's own equality compares by content where a reference is compared by identity.
/// </summary>
internal static class ReceiverAnswers
{
    public static IReadOnlyList<(string Temp, string Flag, string? Taken)> At(Expression expression, bool constructed = false)
    {
        if(LifetimeLowering.Active.AnswerAt(expression) is not { } answer || (Taken(answer, constructed ? "answer.Value" : "answer") is var taken && taken is null && answer.Reach is ReceiverReach.None))
        {
            return [];
        }

        return [.. answer.Receivers.Select(LifetimeLowering.LentAt).OfType<(string Temp, string Flag)>().Select(held => (held.Temp, held.Flag, taken))];
    }

    public static void Open(IReadOnlyList<(string Temp, string Flag, string? Taken)> answers, CSharpWriter writer)
    {
        foreach(var (_, _, taken) in answers)
        {
            writer.Append($"{TypeNames.Of("MistOwnership")}.{(taken is null ? "Handed" : "Answered")}(");
        }
    }

    public static void Close(IReadOnlyList<(string Temp, string Flag, string? Taken)> answers, CSharpWriter writer)
    {
        foreach(var (temp, flag, taken) in answers.Reverse())
        {
            writer.Append(taken is null ? $", ref {flag})" : $", {temp}, ref {flag}, {taken})");
        }
    }

    public static void EmitRuntime(CSharpWriter writer)
    {
        writer.WriteBlankLine();
        writer.WriteLine($"public static T Answered<T, TReceiver>(T value, TReceiver receiver, scoped ref bool owned, {TypeNames.Of("System.Func")}<T, TReceiver, bool> taken)");
        using(writer.Block())
        {
            writer.WriteLine("owned = owned && !taken(value, receiver);");
            writer.WriteLine("return value;");
        }
    }

    private static string? Taken(ReceiverAnswer answer, string value)
    {
        var type = TypeNameEmitter.Closed(answer.Type);
        if(answer.Receivers.Append(null).Any(receiver => RefStructs.Is(receiver?.Type ?? type)))
        {
            return null;
        }

        return answer.Reach is ReceiverReach.Part
            ? Present(value, type) is { } present ? $"static (answer, _) => {present}" : null
            : Matches(value, type, 0) is { } matches ? $"static (answer, held) => {matches}" : null;
    }

    private static string? Matches(string value, IMistType type, int depth)
    {
        type = BodyEmitter.Unaliased(type);
        if(Indexability.ArrayElement(type) is { } element && YieldedReceivers.CanHideReceiver(element))
        {
            var item = $"item{depth}";
            return Matches(item, element, depth + 1) is { } test
                ? $"({value} is not null && {TypeNames.Of("System.Array")}.Exists({value}, {item} => {test}))" : null;
        }

        if(type is ITupleType tuple && YieldedReceivers.CanHideReceiver(type))
        {
            var tests = new List<string>();
            for(var i = 0; i < tuple.ElementTypes.Count; i++)
            {
                var field = tuple.ElementTypes[i];
                if(YieldedReceivers.CanHideReceiver(field))
                {
                    if(Matches($"{value}.Item{i + 1}", field, depth + 1) is not { } test)
                    {
                        return null;
                    }

                    tests.Add(test);
                }
            }

            return string.Join(" || ", tests);
        }

        return Payload(type) is { } payload ? $"{TypeNames.Of("System.Runtime.CompilerServices.RuntimeHelpers")}.Equals({value}{payload}, held)" : null;
    }

    private static string? Present(string value, IMistType type)
    {
        return ResultTypes.Of(type) is { } result && !LocalLifetimes.IsRelevant(result.Error) ? $"{value}.IsSuccess"
            : OptionalUnion.IsOptional(type) ? $"{value} is not null"
            : null;
    }

    private static string? Payload(IMistType type)
    {
        if(ResultTypes.Of(type) is { } result)
        {
            var value = TypeSubstitution.ForReceiver(result.Type).Apply(result.ValueProperty.Type, AsyncPromotion.Interner);
            return Payload(TypeNameEmitter.Closed(value)) is { } inner ? $".Value{inner}" : null;
        }

        if(OptionalUnion.InnerType(type) is { } present)
        {
            return Payload(present) is { } inner ? inner.Length == 0 ? "" : $"?{inner}" : null;
        }

        return type is UnionType union ? union.Constituents.Any(member => LocalLifetimes.Members(member) is { Count: > 0 }) ? null : ".Payload" : "";
    }
}