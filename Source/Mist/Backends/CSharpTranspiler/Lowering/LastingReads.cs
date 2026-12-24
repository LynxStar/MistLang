using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The dependent parameter reads that must outlive the block they are lent in. Stage 5 judges such a read without its
/// route, because the route follows from every use in the program. C# judges what is written: it ends a constant with the
/// block, and a getter's result too where a ref struct is stored. An array element lasts under both rules.
/// </summary>
internal static class LastingReads
{
    public static string? ElementType(Expression expression)
    {
        if(SlotOf(expression) is not { } slot)
        {
            return null;
        }

        var plan = LifetimeLowering.Active;
        return (!SlotRoutes.IsValueRouted(slot) && plan.StoredSlots.Value.Contains(expression))
            || (plan.RefScopes.LendsRead(expression) && !IsStorageOrGetter(expression, slot))
                ? SlotRoutes.Keyword(slot)
                : null;
    }

    private static TypeParameter? SlotOf(Expression expression)
    {
        return expression switch
        {
            PropertyReferenceExpression { Property.ProjectedParameter: { } projected } => projected,
            MemberAccessExpression { Member: PropertyResult { Property.ProjectedParameter: { } projected } } => projected,
            MemberAccessExpression { Member: TypeResult { Type: TypeParameter { IsDependent: true, IsPack: false } slot } } => slot,
            _ => null,
        };
    }

    private static bool IsStorageOrGetter(Expression expression, TypeParameter slot)
    {
        if(expression is not MemberAccessExpression access)
        {
            return !SlotRoutes.IsValueRouted(slot);
        }

        if(ProjectedValueAccess.Supplied(access) is not null)
        {
            return false;
        }

        if(InstanceSlotReads.Through(access) is not var (closing, _))
        {
            return ProjectedValueAccess.Declaring(access) is null || !SlotRoutes.IsValueRouted(slot);
        }

        return SlotRoutes.IsValueRouted(slot)
            ? slot.DeclaringType is ClassType
            : SlotBases.Answered(closing) is { } based ? based.Definition is not AbstractType : InstanceSlotReads.IsPlainRead(access.Receiver);
    }
}