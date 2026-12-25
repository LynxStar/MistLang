using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed record CallableGetter(object Member, Scope Scope, PropertyAccessor? Getter, bool Fixed)
{
    public static CallableGetter? Of(Expression site)
    {
        if(!CanCarry(site.Type))
        {
            return null;
        }

        return site switch
        {
            PropertyReferenceExpression reference => Of(reference.Property),
            ExtensionPropertyAccessExpression extension => Of(extension.Property),
            MemberAccessExpression { Member: PropertyResult property } => Of(property.Property),
            IndexExpression index => Of(index.Indexer),
            _ => null,
        };
    }

    public static bool CanCarry(IMistType type)
    {
        return type switch
        {
            FunctionType or TypeParameter => true,
            UnionType union => union.Constituents.Any(CanCarry),
            ITupleType tuple => tuple.ElementTypes.Any(CanCarry),
            _ => false,
        };
    }

    public static CallableGetter? Of(object? member)
    {
        return member switch
        {
            Property { Scope: { } scope } property => new(property, scope, property.Getter,
                property.DeclaringBlock is not null || HasFixedTarget(property.Modifiers, property.DeclaringType)),
            Indexer { Scope: { } scope } index => new(index, scope, index.Getter, HasFixedTarget(index.Modifiers, index.DeclaringType)),
            _ => null,
        };
    }

    private static bool HasFixedTarget(MemberModifiers modifiers, MemberType? owner)
    {
        return modifiers is { IsStatic: true } or { IsSealed: true } || owner is StructType or ClassType { IsSealed: true }
            || FunctionValueUses.HasMistReceiver(owner);
    }

    public static object? RootOf(PropertyAccessor? getter)
    {
        return (object?)getter?.Body ?? getter?.ExpressionBody;
    }
}