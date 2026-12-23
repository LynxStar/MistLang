using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The reads that hand their reader a value nothing else holds: an operator, a slice, and a getter whose body makes what
/// it returns. An auto accessor and a getter that only reads storage back answer with a value their holder still ends,
/// and a getter projected from the CLR has no body to tell the two apart, so it is taken to do the same.
/// </summary>
internal static class YieldedReads
{
    public static bool Yields(Expression read)
    {
        return Yields(read, new HashSet<PropertyAccessor>(ReferenceEqualityComparer.Instance));
    }

    private static bool Yields(Expression read, HashSet<PropertyAccessor> entered)
    {
        return read switch
        {
            ArrayLiteralExpression => true,
            BinaryExpression { Operator: { } called } => Yields(called.Modifiers),
            UnaryExpression { Operator: { } called } => Yields(called.Modifiers),
            IndexExpression { Slice.Method: { } sliced } => Yields(sliced.Modifiers),
            IndexExpression index when (index.Slice?.Indexer ?? index.Indexer ?? index.FromEnd?.Indexer) is { } indexer
                => Yields(indexer.Modifiers) && Makes(indexer.Getter, indexer.DeclaringType, entered),
            _ when PropertyOf(read) is { } property => Yields(property.Modifiers) && Makes(property.Getter, property.DeclaringType, entered),
            _ => false,
        };
    }

    private static Property? PropertyOf(Expression read)
    {
        return read switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => property,
            PropertyReferenceExpression { Property: var property } => property,
            ExtensionPropertyAccessExpression { Property: var property } => property,
            _ => null,
        };
    }

    private static bool Yields(MemberModifiers modifiers)
    {
        return modifiers is { IsRef: false, IsIntrinsic: false, IsClrProjected: false };
    }

    private static bool Makes(PropertyAccessor? getter, IMistType? declaring, HashSet<PropertyAccessor> entered)
    {
        if(getter is null || (getter.IsAuto && declaring is not AbstractType) || !entered.Add(getter))
        {
            return false;
        }

        var returned = getter.ExpressionBody is { } body ? [body] : getter.Body is { } block ? BodyWalker.Returned(block, byReference: false) : [];
        var leaves = returned.SelectMany(Operands.Selected).ToList();
        return leaves.Count == 0 || leaves.Exists(leaf => !IsStored(leaf, entered));
    }

    private static bool IsStored(Expression leaf, HashSet<PropertyAccessor> entered)
    {
        return leaf switch
        {
            FieldReferenceExpression or BackingFieldReferenceExpression or AssignmentExpression or VoidLiteralExpression
                or MemberAccessExpression { Member: FieldResult } => true,
            IndexExpression or MemberAccessExpression { Member: PropertyResult } or PropertyReferenceExpression or ExtensionPropertyAccessExpression
                => !Yields(leaf, entered),
            _ => false,
        };
    }
}