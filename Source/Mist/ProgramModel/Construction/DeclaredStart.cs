using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

/// <summary>
/// Whether a struct declares a starting value other than zero. That is all that keeps packed storage from starting as
/// zero bits, because those bits already read as the default of every enum and range.
/// </summary>
internal static class DeclaredStart
{
    public static bool Within(IMistType type, Func<IReadOnlyList<IMistType>, IReadOnlyList<IMistType>>? expand = null)
    {
        return Within(type, expand, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    public static bool Of(IMistType type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) is StructType declaration
            && (On(declaration) || (declaration.BaseType is { } baseType && Of(baseType)));
    }

    public static bool On(StructType declaration)
    {
        return InstanceStorage.Of(declaration).Any(slot => Defaultability.BlockEntry(declaration, slot) switch
        {
            DefaultBindingEntry => true,
            DefaultValueEntry entry => !WritesZero(slot.Type, entry.Value),
            _ => slot.Initializer is { } value && !WritesZero(slot.Type, value),
        });
    }

    private static bool Within(IMistType type, Func<IReadOnlyList<IMistType>, IReadOnlyList<IMistType>>? expand, HashSet<IMistType> visited)
    {
        if(!visited.Add(type))
        {
            return false;
        }

        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => within(aliased),
            ConstructedType { Definition: TypeAlias { AliasedType: { } aliased } } constructed
                => within(TypeSubstitution.ForReceiver(constructed).Apply(aliased, interner: null)),
            RefinedType refined => within(refined.BaseType),
            Newtype { SourceType: { } source } => within(source),
            ConstructedType { Definition: Newtype { SourceType: { } source } } constructed
                => within(TypeSubstitution.ForReceiver(constructed).Apply(source, interner: null)),
            ITupleType tuple => (expand?.Invoke(tuple.ElementTypes) ?? tuple.ElementTypes).Any(within),
            _ when Of(type) => true,
            _ => ValueStorage.Describe(type) is var layout
                && ((layout.BaseType is { } baseType && within(baseType)) || layout.Fields.Any(field => within(field.Type))),
        };

        bool within(IMistType held)
        {
            return Within(held, expand, visited);
        }
    }

    private static bool WritesZero(IMistType storage, Expression value)
    {
        return value switch
        {
            DefaultExpression { Type: var type } when ReferenceEquals(type, storage) => true,
            TupleLiteralExpression tuple when storage is ITupleType { ElementTypes: var elements } && elements.Count == tuple.Elements.Count
                => elements.Zip(tuple.Elements).All(element => WritesZero(element.First, element.Second)),
            _ when ConversionRelation.Unrefined(storage) is not StructType { IsIntrinsic: true } => false,
            _ => DefaultConstant.Evaluate(value) is { } constant && DefaultConstant.IsZero(constant),
        };
    }
}