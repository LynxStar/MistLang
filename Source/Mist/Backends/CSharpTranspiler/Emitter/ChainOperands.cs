using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// What a chain clause C# keeps as a clause must hold of its own operands. The clause has no statement, so
/// each is captured into a variable the clause declares and the body can see: one lent to the chained
/// constructor ends as the body begins, and a later argument that may throw runs in a host that ends every
/// operand captured before it. Nothing in C# runs between the clause and the body when the chained constructor
/// itself throws, so on that path a lent operand is left unended.
/// </summary>
internal static class ChainOperands
{
    public static List<Captured> Of(Constructor constructor)
    {
        if(ChainCalls.Of(constructor) is not { Constructor: { } chained } call)
        {
            return [];
        }

        var lent = LentValues.Of(call).Where(found => !found.Parameter.Modifier.IsRef).Select(found => found.Value).ToList();
        var taken = HeldOperands.Of(call).ToList();
        var captured = new List<Captured>();
        for(var i = 0; i < call.Arguments.Count; i++)
        {
            var operand = Operands.Unwrapped(call.Arguments[i]);
            var lends = lent.Contains(operand);
            if((lends || taken.Contains(operand)) && ParameterAt(chained, call.Arguments.Count, i) is { } parameter
                && !ConstructionLowering.Carries(parameter.Type))
            {
                captured.Add(new Captured(call.Arguments[i], operand, i, lends, BodyEmitter.TemporaryName()));
            }
        }

        return captured;
    }

    public static List<Captured> EndedBy(Expression argument, Constructor constructor, List<Captured> captured)
    {
        var index = constructor.ChainArgumentsList.IndexOf(argument);
        return index < 0 || constructor.ChainedConstructor is not { } chained || !LocalLifetimes.ArgumentMayThrow(argument)
            || ParameterAt(chained, constructor.ChainArgumentsList.Count, index) is not { Modifier.IsRef: false }
            ? []
            : [.. captured.Where(operand => operand.Index < index)];
    }

    public static string Capturing(Captured operand, string value)
    {
        LifetimeLowering.RequireRuntime();
        return $"{TypeNames.Of("MistOwnership")}.Present({value}, out var {operand.Name})";
    }

    public static void EmitEnds(IEnumerable<Captured> captured, CSharpWriter writer)
    {
        foreach(var operand in captured.Reverse())
        {
            writer.WriteLine(DropInsertion.EndChain(operand.Name, operand.Value.Type, blocking: false));
        }
    }

    private static Parameter? ParameterAt(Constructor chained, int count, int index)
    {
        var slot = ValuePack.SlotOf(chained.ParametersList, count, index);
        return slot < chained.ParametersList.Count ? chained.ParametersList[slot] : null;
    }

    internal sealed record Captured(Expression Argument, Expression Value, int Index, bool Lent, string Name);
}