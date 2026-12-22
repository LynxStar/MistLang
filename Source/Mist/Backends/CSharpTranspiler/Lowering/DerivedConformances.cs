using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The types whose derived <c>IClonable</c> conformance the emitted C# needs without a constraint naming it: a value
/// converted to the closing or tested for it, or a declared abstract that extends it. Read from the types each site was
/// bound against, because substitution forms closings no source names, such as an inferred type argument's.
/// </summary>
internal static class DerivedConformances
{
    public static IEnumerable<ConcreteType> ConvertedBy(object node, TypeInterner interner)
    {
        return ValueTargets.Of(node, interner).SelectMany(Converted).Concat(node switch
        {
            BinaryExpression { ParameterTypes: { } types } binary => Operands([binary.Left, binary.Right], types),
            UnaryExpression { ParameterTypes: { } types } unary => Operands([unary.Operand], types),
            CompoundAssignmentExpression { ParameterTypes: { } types } compound => Operands([compound.Target, compound.Value], types),
            CastExpression { Operator: null } cast => Converted(cast.Operand.Type, cast.Type),
            AsExpression conversion => Converted(conversion.Operand.Type, conversion.TargetType),
            TypeTestPattern { NarrowedType: var tested } when Structural(tested) is ConstructedType { TypeArguments: [var self] } => Converted(self, tested),
            _ => [],
        });
    }

    public static IEnumerable<ConcreteType> ConvertedBy(MistType type, TypeInterner interner)
    {
        return ValueTargets.Declared(type, interner).SelectMany(Converted);
    }

    public static IEnumerable<ConcreteType> ConvertedBy(ExtensionBlock block)
    {
        return ValueTargets.Getters(block).SelectMany(Converted);
    }

    public static bool Inherits(ConcreteType type, AbstractType clonable)
    {
        return type.DerivedCloneConformance is not null
            && ConversionRelation.Bases(type)
                .Where(declared => Definition(declared) is AbstractType definition && !ReferenceEquals(definition, clonable))
                .SelectMany(declared => ConversionClassifier.ClosingsOf(declared, clonable))
                .Any(closing => ReferenceEquals(Definition(closing.TypeArguments[0]), type));
    }

    private static IEnumerable<ConcreteType> Operands(IReadOnlyList<Expression> operands, IReadOnlyList<IMistType> types)
    {
        return operands.Zip(types).SelectMany(pair => Converted(pair.First.Type, pair.Second));
    }

    private static IEnumerable<ConcreteType> Converted(ValueTarget target)
    {
        return Converted(target.From, target.To);
    }

    private static IEnumerable<ConcreteType> Converted(IMistType from, IMistType to)
    {
        return (Structural(from), Structural(to)) switch
        {
            (UnionType source, var target) => source.Constituents.SelectMany(constituent => Converted(constituent, target)),
            (var source, UnionType target) => target.Constituents.SelectMany(constituent => Converted(source, constituent)),
            (ITupleType source, ITupleType target) => source.ElementTypes.Zip(target.ElementTypes)
                .SelectMany(pair => Converted(pair.First, pair.Second)),
            (var source, ConstructedType { TypeArguments: [var self] } closing)
                when closing.Definition.FullyQualifiedName == WellKnownTypes.IClonable.FullyQualifiedName => Deriving(source, self),
            _ => [],
        };
    }

    private static IEnumerable<ConcreteType> Deriving(IMistType source, IMistType self)
    {
        for(var current = Definition(source) as ConcreteType; current is not null; current = Definition(current.BaseType) as ConcreteType)
        {
            if(current.DerivedCloneConformance is not null && ReferenceEquals(current, Definition(self)))
            {
                yield return current;
            }
        }
    }

    private static IMistType Structural(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Structural(aliased),
            RefinedType refined => Structural(refined.BaseType),
            INamedTupleType named => named.Underlying,
            _ => type,
        };
    }

    private static IMistType? Definition(IMistType? type)
    {
        return type is null ? null : Structural(type) is ConstructedType constructed ? constructed.Definition : Structural(type);
    }
}