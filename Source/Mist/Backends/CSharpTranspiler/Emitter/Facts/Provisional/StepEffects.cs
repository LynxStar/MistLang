using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter.Facts.Provisional;

internal static class StepEffects
{
    public static List<LoweredLocal> Captured(LoweredBlock block, IReadOnlyList<LoweredLocal> parameters)
    {
        var own = new HashSet<LoweredLocal>(parameters);
        var used = new List<LoweredLocal>();
        foreach(var step in StepWalk.Statements(block))
        {
            if(StepWalk.Declared(step) is { } local)
            {
                _ = own.Add(local);
            }

            used.AddRange(StepWalk.Locals(step));
        }

        return [.. used.Where(local => !own.Contains(local)).Distinct()];
    }

    public static bool MayThrow(Operation operation)
    {
        return operation switch
        {
            StorageDefault => false,
            Copy { Value: Constant or LocalValue or LocalPlace } => false,
            Test { Kind: not TestKind.Regex, Value: Constant or LocalValue or LocalPlace } => false,
            UnaryOperation { Kind: UnaryOperatorKind.LogicalNot, Operand: Constant or LocalValue or LocalPlace } => false,
            _ => true,
        };
    }

    public static bool MayThrow(Store store)
    {
        return store.Target is not LocalPlace || store.Value is Place and not LocalPlace;
    }
}