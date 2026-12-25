using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class AsyncAccessors
{
    public static bool Applies(PropertyAccessor? accessor, IReadOnlySet<object>? suspending)
    {
        return AsyncPromotion.EmitsAsync(accessor, suspending);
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
        return Member(target) switch
        {
            Property property => writes ? property.Setter : property.Getter,
            Indexer indexer => writes ? indexer.Setter : indexer.Getter,
            _ => null,
        };
    }

    public static object? Member(Expression target)
    {
        return target switch
        {
            PropertyReferenceExpression reference => reference.Property,
            MemberAccessExpression { Member: PropertyResult found } => found.Property,
            ExtensionPropertyAccessExpression extension => extension.Property,
            IndexExpression index => index.Indexer,
            _ => null,
        };
    }

    public static bool IsUse(Expression expression)
    {
        return AsyncPromotion.IsPromoted(Called(expression));
    }

    public static string Name(object member, PropertyAccessor accessor)
    {
        var (name, setter, node) = member is Property property
            ? (property.Name, property.Setter, property.DeclarationNode)
            : ("Item", ((Indexer)member).Setter, ((Indexer)member).DeclarationNode);
        return Name(name, ReferenceEquals(accessor, setter), node?.Span.Start ?? 0);
    }

    public static string Name(string name, bool setter, int offset)
    {
        return $"__{(setter ? "Set" : "Get")}_{name}_{offset}";
    }
}