using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
            BinaryExpression { ParameterTypes: { } types } binary => Operated([binary.Left, binary.Right], types),
            UnaryExpression { ParameterTypes: { } types } unary => Operated([unary.Operand], types),
            CompoundAssignmentExpression { ParameterTypes: { } types } compound => Operated([compound.Target, compound.Value], types),
            CastExpression { Operator: null } cast => Converted(cast.Operand.Type, cast.Type),
            AsExpression conversion => Tested(conversion.TargetType),
            TypeTestPattern test => Tested(test.NarrowedType),
            InvocationExpression { Method: { } called } call => Received(Operands.ReceiverOf(call), called),
            FunctionReferenceExpression reference => Received(reference.Receiver, reference.Method),
            ExtensionPropertyAccessExpression { Property.Modifiers.IsStatic: false } access => Received(access.Receiver, access.Block, access.BlockClosing),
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

    public static IEnumerable<TypeParameter> OpenlyTested(object node)
    {
        var tested = node switch
        {
            AsExpression conversion => conversion.TargetType,
            TypeTestPattern test => test.NarrowedType,
            _ => null,
        };

        return tested is null ? [] : TestedSelves(tested).Select(Structural).OfType<TypeParameter>();
    }

    public static IEnumerable<ConcreteType> Closing(
        IEnumerable<TypeParameter> tested, ConstraintClosureRegistry closures, IEnumerable<(Method Slot, Method Answer)> answers)
    {
        var pending = new Queue<TypeParameter>(tested);
        if(pending.Count == 0)
        {
            yield break;
        }

        var arguments = closures.Closings.Concat(closures.OpenClosings).Select(closing => (closing.Parameter, closing.Argument))
            .Concat(closures.MemberClosings.SelectMany(closing => closing.Substitution.Bindings.Select(bound => (Parameter: bound.Key, Argument: bound.Value))))
            .Concat(answers.SelectMany(answer => answer.Answer.TypeParametersList.Zip(answer.Slot.TypeParametersList, (own, slot) => (Parameter: own, Argument: (IMistType)slot))))
            .ToLookup(closing => closing.Parameter, closing => Definition(closing.Argument), ReferenceEqualityComparer.Instance);
        var seen = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        while(pending.TryDequeue(out var parameter))
        {
            foreach(var argument in seen.Add(parameter) ? arguments[parameter] : [])
            {
                if(argument is TypeParameter forwarded)
                {
                    pending.Enqueue(forwarded);
                }
                else if(argument is ConcreteType { DerivedCloneConformance: not null } type)
                {
                    yield return type;
                }
            }
        }
    }

    public static bool Inherits(ConcreteType type, AbstractType clonable)
    {
        return type.DerivedCloneConformance is not null
            && ConversionRelation.Bases(type)
                .Where(declared => Definition(declared) is AbstractType definition && !ReferenceEquals(definition, clonable))
                .SelectMany(declared => ConversionClassifier.ClosingsOf(declared, clonable))
                .Any(closing => ReferenceEquals(Definition(closing.TypeArguments[0]), type));
    }

    private static IEnumerable<ConcreteType> Operated(IReadOnlyList<Expression> operands, IReadOnlyList<IMistType> types)
    {
        return operands.Zip(types).SelectMany(pair => Converted(pair.First.Type, pair.Second));
    }

    private static IEnumerable<ConcreteType> Received(Expression? receiver, Method called)
    {
        return called.Modifiers.IsStatic ? [] : Received(receiver, called.DeclaringBlock, called.BlockClosing);
    }

    private static IEnumerable<ConcreteType> Received(Expression? receiver, ExtensionBlock? block, TypeSubstitution? closing)
    {
        return receiver is not null && block?.ResolvedReceiverType is { } declared
            ? Converted(receiver.Type, (closing ?? TypeSubstitution.Empty).Apply(declared, interner: null))
            : [];
    }

    private static IEnumerable<ConcreteType> Tested(IMistType type)
    {
        return TestedSelves(type).SelectMany(self => Deriving(self, self));
    }

    private static IEnumerable<IMistType> TestedSelves(IMistType type)
    {
        var parts = Declarations.Parts(Structural(type)).SelectMany(TestedSelves);
        return Clonable(type) is { } self ? parts.Prepend(self) : parts;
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
            (TypeParameter source, var target) => UnprovenConversion.Bounds(source).SelectMany(bound => Converted(bound, target)),
            (var source, var target) when LiteralBinder.ArrayElementType(source) is { } element
                && LiteralBinder.ArrayElementType(target) is { } targetElement => Converted(element, targetElement),
            (var source, var target) when Clonable(target) is { } self => Deriving(source, self),
            (IFunctionType source, IFunctionType target) => Converted(source.ReturnType, target.ReturnType),
            (var source, ConstructedType { Definition: AbstractType definition } target) when TestedSelves(target).Any() =>
                Closings(source, definition).SelectMany(given => Covariant(given, target, definition)),
            _ => [],
        };
    }

    private static IEnumerable<ConstructedType> Closings(IMistType source, AbstractType definition)
    {
        return source is ConstructedType given && ReferenceEquals(given.Definition, definition) ? [given] : ConversionClassifier.ClosingsOf(source, definition);
    }

    private static IEnumerable<ConcreteType> Covariant(ConstructedType given, ConstructedType target, AbstractType definition)
    {
        return definition.TypeParametersList.Zip(given.TypeArguments, target.TypeArguments)
            .Where(slot => ClrSpelling.IsCovariant(definition, slot.First)).SelectMany(slot => Converted(slot.Second, slot.Third));
    }

    private static IMistType? Clonable(IMistType type)
    {
        return Structural(type) is ConstructedType { TypeArguments: [var self] } closing
            && closing.Definition.FullyQualifiedName == WellKnownTypes.IClonable.FullyQualifiedName ? self : null;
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