using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class LentCopies
{
    public static bool Fresh(Expression value, CloneDerivation clones)
    {
        var leaves = Operands.Selected(value).ToList();
        return leaves.Count != 0 && leaves.TrueForAll(leaf => FreshLeaf(leaf, clones));
    }

    private static bool FreshLeaf(Expression leaf, CloneDerivation clones)
    {
        return leaf switch
        {
            ReplaceExpression or InvocationExpression { Signature.Modifiers.IsRef: true } => false,
            InvocationExpression { Method: var called } when ForeignMembers.Is(called) && OwnedTypes.IsOwnedValue(leaf.Type, clones)
                => ClrBoundary.OwnsResult(called, leaf.Type, clones),
            NewExpression { Constructor: var called } when ForeignMembers.Is(called) && OwnedTypes.IsOwnedValue(leaf.Type, clones)
                => ClrBoundary.OwnsResult(called, leaf.Type, clones),
            CloneExpression clone => !CloneDemand.IsSkipped(clone) || Fresh(clone.Source, clones),
            InvocationExpression or NewExpression or DefaultExpression or TupleLiteralExpression => true,
            CastExpression or ImplicitConversionExpression when CallArguments.Of(leaf, clones) is [{ Converted: true }] => true,
            _ => TaskSources.Fresh(leaf, clones) || TaskSources.Consumed(leaf),
        };
    }
}