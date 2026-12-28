using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly record struct ConvertedValue(IMistType Type, IMistType As, bool Boxed = false, TupleLiteralExpression? Written = null)
{
    public static IEnumerable<ConvertedValue> Yielded(IUnionRepresentation representation, Expression expression)
    {
        IReadOnlyList<Expression> sources = expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => [conversion.Operand],
            CastExpression { Operator: null } cast => [cast.Operand],
            AsExpression converted => [converted.Operand],
            SwitchExpression choice => [.. choice.Arms.Select(arm => arm.Result)],
            CoalesceExpression coalesce => [coalesce.Left, coalesce.Right],
            _ => [],
        };

        return sources.Count == 0
            ? [new ConvertedValue(expression.Type, (expression as TupleLiteralExpression)?.UnionEntry?.Constituent ?? expression.Type, Written: expression as TupleLiteralExpression)]
            : sources.SelectMany(source => Yielded(representation, source).SelectMany(leaf => Carried(representation, leaf, source.Type, expression.Type)));
    }

    private static IEnumerable<ConvertedValue> Carried(IUnionRepresentation representation, ConvertedValue leaf, IMistType from, IMistType to)
    {
        if(leaf.Boxed)
        {
            return [leaf];
        }

        var target = Inner(to);
        if(Inner(from) is UnionType && target is not UnionType)
        {
            return [leaf with { As = from, Boxed = true }];
        }

        if(Inner(leaf.As) is not ITupleType held)
        {
            return [leaf];
        }

        if(target is not UnionType union)
        {
            return target is ITupleType tuple && tuple.ElementTypes.Count == held.ElementTypes.Count ? [leaf with { As = tuple }] : [leaf];
        }

        var conversion = UnionConversion.Bind(representation, leaf.As, union, leaf.Written);
        var reached = conversion.Entries.Where(entry => entry.Outcome != EntryOutcome.RuledOut && entry.Shape is ITupleType)
            .Select(entry => leaf with { As = entry.Shape });

        return reached.DefaultIfEmpty(leaf);
    }

    public static IEnumerable<ConvertedValue> At(IUnionRepresentation representation, ConvertedValue leaf, int index)
    {
        if(Inner(leaf.Type) is not ITupleType held || index >= held.ElementTypes.Count)
        {
            return [];
        }

        var element = held.ElementTypes[index];
        var parts = leaf.Written?.Elements[index] is { } written && Yielded(representation, written).ToList() is [{ Written: not null }] nested
            ? nested.SelectMany(part => ConversionRelation.IsIdentity(written.Type, element) ? [part] : Carried(representation, part, written.Type, element))
            : [new ConvertedValue(element, element)];

        return !leaf.Boxed && ElementAt(leaf.As, held, index) is { } met ? parts.SelectMany(part => Carried(representation, part, element, met)) : parts;
    }

    public static IMistType? ElementAt(IMistType type, ITupleType like, int index)
    {
        return Inner(type) is ITupleType tuple && tuple.ElementTypes.Count == like.ElementTypes.Count ? tuple.ElementTypes[index] : null;
    }

    public static bool Apart(IUnionRepresentation representation, IMistType tested, IMistType met, IMistType name)
    {
        return Inner(tested) is UnionType union && union.Constituents.Any(member => representation.Spelt(member, met)
            && ConversionClassifier.Classify(member, name) is ConversionKind.Identity && ConversionClassifier.Classify(member, met) is not ConversionKind.Identity);
    }

    public static IMistType Inner(IMistType type)
    {
        return Unwrapped(OptionalUnion.InnerType(type) ?? type);
    }

    internal static IMistType Unwrapped(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Unwrapped(aliased),
            ConstructedType { Definition: TypeAlias { AliasedType: { } aliased } } alias
                => Unwrapped(TypeSubstitution.ForReceiver(alias).Apply(aliased, interner: null)),
            RefinedType refined => Unwrapped(refined.BaseType),
            LiftedType lifted => Unwrapped(lifted.Type),
            Newtype { SourceType: { } source } => Unwrapped(source),
            ConstructedType { Definition: Newtype { SourceType: { } source } } newtype
                => Unwrapped(TypeSubstitution.ForReceiver(newtype).Apply(source, interner: null)),
            _ => type,
        };
    }
}