using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class LifetimeLowering
{
    [ThreadStatic]
    private static Dictionary<string, string>? constructed;

    [ThreadStatic]
    private static Dictionary<string, (HeldTask Held, bool OwesResult, bool MayHandOn)>? started;

    public static List<(string Temp, string Flag, IMistType Type)> LendToScope(Statement statement, CSharpWriter writer)
    {
        return lent is null ? [] : HoldFresh(FreshReceivers.In(EmissionFlow.Graphs, statement), writer);
    }

    /// <summary>
    /// What one evaluation of a loop's condition makes. The body ends it as it begins, and the round's own cleanup on
    /// every way out that does not reach the body.
    /// </summary>
    public static List<(string Temp, string Flag, IMistType Type)> LendToRound(Expression condition, Block body, CSharpWriter writer)
    {
        if(lent is null || renewed is null)
        {
            return [];
        }

        var held = HoldFresh(FreshReceivers.Within(EmissionFlow.Graphs, condition).Except(OwedApart(condition) ?? []), writer);
        if(held.Count > 0)
        {
            renewed[body] = [.. Renewed(body), .. Enumerable.Reverse(held)];
        }

        return held;
    }

    private static List<(string Temp, string Flag, IMistType Type)> HoldFresh(IEnumerable<Expression> values, CSharpWriter writer)
    {
        return [.. values.Where(value => !lent!.ContainsKey(value)).Select(value => Hold(value, writer))];
    }

    public static void Unheld(Expression value, Action emit)
    {
        _ = lent!.Remove(value, out var held);
        emit();
        lent[value] = held;
    }

    internal static (HeldTask Held, bool OwesResult, bool MayHandOn)? StartedAs(string temp)
    {
        return started is not null && started.TryGetValue(temp, out var task) ? task : null;
    }

    internal static string? ConstructionOf(string temp)
    {
        return constructed?.GetValueOrDefault(temp);
    }

    internal static string? DeclareConstruction(Expression receiver, CSharpWriter writer)
    {
        if(!LocalLifetimes.EntersRelevant(EmissionFlow.Graphs, receiver.Type) || !(ConstructionLowering.CarriesValue(receiver) || ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(receiver.Type))))
        {
            return null;
        }

        var state = BodyEmitter.TemporaryName();
        writer.WriteLine($"{ConstructionLowering.Runtime()}.State {state} = true;");
        return state;
    }
}