using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class LentCopies
{
    public static bool ClonesOperand(Parameter parameter, Expression operand, CloneDerivation clones, Func<CloneExpression, bool>? skipped = null)
    {
        return parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed }
            && !LendingConvention.ByLocation(parameter) && LendingConvention.Of(operand.Type, clones) == LendForm.Clone
            && !Fresh(operand, clones, skipped);
    }

    public static bool ClonesArgument(Parameter parameter, Expression operand, CloneDerivation clones, Func<CloneExpression, bool>? skipped = null)
    {
        return LendingConvention.ClonesStructCopy(parameter, operand.Type, clones) && !Fresh(operand, clones, skipped);
    }

    public static OwnedCopy? Lease(StructLease lease, LocalDeclarationStatement declaration, CloneDerivation clones, Func<CloneExpression, bool>? skipped = null)
    {
        return lease == StructLease.Clone && declaration.Initializer is { } value && !Fresh(value, clones, skipped)
            ? OwnedStructCopies.Of(declaration.Local.Type, clones)
            : null;
    }

    public static bool Fresh(Expression value, CloneDerivation clones, Func<CloneExpression, bool>? skipped = null)
    {
        var leaves = Operands.Selected(value).ToList();
        return leaves.Count != 0 && leaves.TrueForAll(leaf => FreshLeaf(leaf, clones, skipped ?? CloneDemand.IsSkipped));
    }

    private static bool FreshLeaf(Expression leaf, CloneDerivation clones, Func<CloneExpression, bool> skipped)
    {
        return leaf switch
        {
            ReplaceExpression or InvocationExpression { Signature.Modifiers.IsRef: true } => false,
            InvocationExpression { Method: var called } when ForeignMembers.Is(called) && OwnedTypes.IsOwnedValue(leaf.Type, clones)
                => ClrBoundary.OwnsResult(called, leaf.Type, clones),
            NewExpression { Constructor: var called } when ForeignMembers.Is(called) && OwnedTypes.IsOwnedValue(leaf.Type, clones)
                => ClrBoundary.OwnsResult(called, leaf.Type, clones),
            CloneExpression clone => !skipped(clone) || Fresh(clone.Source, clones, skipped),
            InvocationExpression or NewExpression or DefaultExpression or TupleLiteralExpression => true,
            CastExpression or ImplicitConversionExpression when CallArguments.Of(leaf, clones) is [{ Converted: true }] => true,
            _ when LentValues.IsConversionCall(leaf) => true,
            _ => TaskSources.Fresh(leaf, clones) || TaskSources.Consumed(leaf),
        };
    }
}