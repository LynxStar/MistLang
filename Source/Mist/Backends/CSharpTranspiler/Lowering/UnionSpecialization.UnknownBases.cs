using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    /// <summary>
    /// A base closed with <c>unknown</c> whose constructor is handed a view of another closing. One C# generic takes the
    /// nominal closing there, which no such object is, while a copy for that closing takes <c>dynamic</c>. C# converts a
    /// <c>dynamic</c> element of a tuple literal at run time, so where the copies would have no end and only such elements
    /// ask for them (<paramref name="copiesConverted"/> is false), the generic stays.
    /// </summary>
    private static MemberType? BaseTakingView(IMistType derived, TypeSubstitution closing, bool copiesConverted)
    {
        using var closed = TypeNameEmitter.Substituting(closing);

        return derived is ClassType { BaseType: { } written } type
            && BodyEmitter.Unaliased(closing.Apply(written, interner: null)) is ConstructedType { Definition: ClassType { Assembly.Kind: not MistAssemblyKind.Ambient } declared } reached
            && TypeParameterOccurrences.BearsUnknown(reached)
            && type.ConstructorsList.Exists(constructor => constructor.ChainKind == ConstructorChainKind.Base && HandsView(constructor, closing, copiesConverted))
                ? declared
                : null;
    }

    private static UnionSpecialization Discover(ProgramModelClass model, DiagnosticBag diagnostics)
    {
        UnionSpecialization? plan = null;
        var reported = diagnostics.Withhold(() => plan = Discover(model, diagnostics, copiesConverted: true));
        if(plan is null)
        {
            reported.Discard();
            return Discover(model, diagnostics, copiesConverted: false)!;
        }

        reported.Commit();
        return plan;
    }

    private static bool HandsView(Constructor constructor, TypeSubstitution closing, bool copiesConverted)
    {
        if(constructor is not { ChainedConstructor.ParametersList: { } parameters, ChainParameterTypes: { } targets })
        {
            return false;
        }

        var collected = BodyEmitter.Collected(constructor.ChainArgumentsList, parameters, targets);

        return constructor.ChainArgumentsList.Index().Any(passed =>
        {
            var (index, target) = collected is var (slot, element) && passed.Index >= slot ? (slot, element)
                : (passed.Index, passed.Index < targets.Count ? targets[passed.Index] : null);

            return target is not null && TypeParameterReach.Carried(parameters[index].Type).Count > 0 && HandsView(passed.Item, target, closing, copiesConverted);
        });
    }

    private static bool HandsView(Expression argument, IMistType target, TypeSubstitution closing, bool copiesConverted)
    {
        var taken = Present(closing.Apply(target, interner: null));

        return Operands.Selected(argument).Any(value => value switch
        {
            TupleLiteralExpression literal when taken is ITupleType tuple && literal.Elements.Count == tuple.ElementTypes.Count
                => literal.Elements.Zip(tuple.ElementTypes).Any(element => (copiesConverted || !DynamicOperands.Is(element.First))
                    && HandsView(element.First, element.Second, closing, copiesConverted)),
            ArrayLiteralExpression => DynamicOperands.Respells(taken),
            _ => IsView(closing.Apply(value.Type, interner: null), taken),
        });
    }

    private static bool IsView(IMistType held, IMistType target)
    {
        return (Present(held), Present(target)) switch
        {
            (ITupleType given, ITupleType taken) => given.ElementTypes.Zip(taken.ElementTypes).Any(element => IsView(element.First, element.Second)),
            (var given, ConstructedType { Definition: MemberType declared } taken) when DynamicOperands.Respells(taken)
                => (given is ConstructedType && TypeParameterOccurrences.BearsUnknown(given))
                    || (DeclaringConstruction(given, declared) is { } reached && !ConversionRelation.IsIdentity(reached, taken)),
            _ => false,
        };
    }

    private static IMistType Present(IMistType type)
    {
        var unaliased = BodyEmitter.Unaliased(type);
        return OptionalUnion.InnerType(unaliased) is { } present ? BodyEmitter.Unaliased(present) : unaliased;
    }
}