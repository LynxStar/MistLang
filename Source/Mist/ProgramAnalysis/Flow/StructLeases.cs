using Mist.Generated;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Flow;

internal enum StructLease
{
    Copy,
    Location,
    ReadonlyLocation,
}

/// <summary>
/// What a struct-typed lease local is (ownership-v3 Requirement 7.1). A <c>linear</c> or <c>affine</c> struct is never copied,
/// so a borrowed lease of one is its lender's storage location, and a readonly-ref lease whose lender changes while it is live
/// reads that location too. Any other struct is a copy: a lease that needs more than its copy grants is an owned clone, a
/// construction (6.6), so its writes stay on the copy. A location form is Capped where the C# backend cannot hold the location
/// in a <c>ref</c> local: one initializer naming storage by fields, outside any closure, and not a field of a struct's own
/// <c>this</c>, which is the receiver's location only under Requirement 7.2. A Capped lease keeps the copy's tier cap, so a
/// write it would need is refused.
/// </summary>
internal static class StructLeases
{
    public static StructLease? Of(LocalVariable local, LocalOwnership ownership)
    {
        if(!ThisTiers.IsValue(Requirement.Unrefined(local.Type)) || !LocalOwnership.IsCandidate(local) || ownership.Failed(local))
        {
            return null;
        }

        return ownership.Of(local) switch
        {
            ThisTier.Owned or ThisTier.None => null,
            ThisTier.Borrowed when LendingConvention.Located(local.Type) => StructLease.Location,
            ThisTier.ReadonlyRef when ownership.ReadsLive(local) => StructLease.ReadonlyLocation,
            _ => StructLease.Copy,
        };
    }

    public static bool Locates(LocalVariable local, LocalOwnership ownership)
    {
        return Of(local, ownership) is StructLease.Location or StructLease.ReadonlyLocation;
    }

    public static bool Holds(Block body)
    {
        var declarations = BodyWalker.DescendantsAndSelf(body).OfType<LocalDeclarationStatement>()
            .Where(declaration => ThisTiers.IsValue(Requirement.Unrefined(declaration.Local.Type)) && LocalOwnership.IsCandidate(declaration.Local)).ToList();
        return declarations.Count != 0 && LocalOwnership.For(body) is var ownership && declarations.Exists(declaration => Locates(declaration.Local, ownership));
    }

    public static bool Capped(LocalVariable local, IReadOnlyList<Expression> values, Statement? home, bool captured)
    {
        if(captured || home is not LocalDeclarationStatement { Initializer: { } initializer } || values.Count != 1 || !ReferenceEquals(values[0], initializer)
            || Enclosed(local.DeclarationNode))
        {
            return true;
        }

        var lender = OwnershipAnalyzer.Unwrapped(initializer is CloneExpression { IsPending: true } clone ? clone.Source : initializer);
        return lender is not (LocalReferenceExpression or FieldReferenceExpression or MemberAccessExpression { Member: FieldResult })
            || StorageLocations.NotALocation(lender) is not null || InValue(lender) || ReadonlyStorage.Of(lender, member: null) is not null;
    }

    private static bool InValue(Expression location)
    {
        var current = OwnershipAnalyzer.Unwrapped(location);
        while(current is MemberAccessExpression { Member: FieldResult, Receiver: var receiver })
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
        }

        return current switch
        {
            ThisExpression self => ThisTiers.IsValue(Requirement.Unrefined(self.Type)),
            FieldReferenceExpression { Field.DeclaringType: { } declaring } => ThisTiers.IsValue(declaring),
            _ => false,
        };
    }

    private static bool Enclosed(SyntaxNode? node)
    {
        for(var current = node?.Parent; current is not null; current = current.Parent)
        {
            if(current is LambdaExpressionNode or AsyncBlockExpressionUnaryNode or AsyncHintBlockExpressionUnaryNode)
            {
                return true;
            }
        }

        return false;
    }
}