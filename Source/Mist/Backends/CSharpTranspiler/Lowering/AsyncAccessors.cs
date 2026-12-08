using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class AsyncAccessors
{
    public static bool Applies(PropertyAccessor? accessor, IReadOnlySet<object>? suspending)
    {
        return accessor is not null && suspending?.Contains(accessor) == true;
    }

    public static PropertyAccessor? Owning(object root, PropertyAccessor? getter, PropertyAccessor? setter)
    {
        if(ReferenceEquals(root, getter?.Body) || ReferenceEquals(root, getter?.ExpressionBody))
        {
            return getter;
        }

        return ReferenceEquals(root, setter?.Body) || ReferenceEquals(root, setter?.ExpressionBody) ? setter : null;
    }

    public static PropertyAccessor? Called(Expression expression)
    {
        var target = expression switch
        {
            AssignmentExpression assignment => assignment.Target,
            CompoundAssignmentExpression compound => compound.Target,
            _ => expression,
        };
        return Accessor(target, !ReferenceEquals(target, expression));
    }

    public static bool UsesStorage(Expression target)
    {
        return AsyncPromotion.IsPromoted(Accessor(target, false)) || AsyncPromotion.IsPromoted(Accessor(target, true));
    }

    private static PropertyAccessor? Accessor(Expression target, bool writes)
    {
        return target switch
        {
            PropertyReferenceExpression reference => writes ? reference.Property.Setter : reference.Property.Getter,
            MemberAccessExpression { Member: PropertyResult found } => writes ? found.Property.Setter : found.Property.Getter,
            ExtensionPropertyAccessExpression extension => writes ? extension.Property.Setter : extension.Property.Getter,
            IndexExpression { Indexer: { } indexer } => writes ? indexer.Setter : indexer.Getter,
            _ => null,
        };
    }

    public static bool IsUse(Expression expression)
    {
        return AsyncPromotion.IsPromoted(Called(expression));
    }

    public static string Name(string name, bool setter, int offset)
    {
        return $"__{(setter ? "Set" : "Get")}_{name}_{offset}";
    }
}