using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    /// <summary>
    /// A base closed with <c>unknown</c> whose constructor is handed a view of another closing. One C# generic takes the
    /// nominal closing there, which no such object is, while a copy for that closing takes <c>dynamic</c>. C# converts a
    /// <c>dynamic</c> element of a tuple literal at run time, so such an element asks for no copy.
    /// </summary>
    private static MemberType? BaseTakingView(IMistType derived, TypeSubstitution closing)
    {
        using var closed = TypeNameEmitter.Substituting(closing);

        return derived is ClassType { BaseType: { } written } type
            && BodyEmitter.Unaliased(closing.Apply(written, interner: null)) is ConstructedType { Definition: ClassType { Assembly.Kind: not MistAssemblyKind.Ambient } declared } reached
            && TypeParameterOccurrences.BearsUnknown(reached)
            && type.ConstructorsList.Exists(constructor => constructor.ChainKind == ConstructorChainKind.Base && HandsView(constructor, closing))
                ? declared
                : null;
    }

    /// <summary>
    /// The abstracts a class or struct copied for a closing that holds <c>unknown</c> answers with a member the copy spells
    /// <c>dynamic</c>. One C# interface for every closing spells that slot with the nominal closing, which the member then
    /// does not answer, while a copy of the abstract spells it as the member does.
    /// </summary>
    private static IEnumerable<MemberType> AbstractsRespelled(MemberType copied, TypeSubstitution closing)
    {
        if(copied is not ConcreteType)
        {
            return [];
        }

        using var closed = TypeNameEmitter.Substituting(closing);
        var members = Signatures(copied).ToLookup(member => (member.Name, member.Types.Count), member => member.Types);

        return [.. AbstractInheritance.Reached(SlotLift.Reached(copied), interner: null)
            .Where(each => each.Definition.Assembly.Kind is MistAssemblyKind.Self or MistAssemblyKind.Reference
                && Signatures(each.Definition).Any(slot => members[(slot.Name, slot.Types.Count)].Any(member => slot.Types.Zip(member).Any(pair =>
                    !TypeParameterOccurrences.BearsUnknown(pair.First) && DynamicOperands.Respells(pair.Second)
                    && DynamicOperands.Respells(each.Substitution.Apply(pair.First, interner: null))))))
            .Select(each => each.Definition)];
    }

    private static IEnumerable<(string Name, IReadOnlyList<IMistType> Types)> Signatures(MemberType type)
    {
        foreach(var method in type.MethodsList)
        {
            yield return (method.Name, [method.ReturnType, .. method.ParametersList.Select(parameter => parameter.Type)]);
        }

        foreach(var property in type.PropertiesList)
        {
            yield return (property.Name, [property.Type]);
        }

        foreach(var indexer in type.IndexersList)
        {
            yield return ("this", [indexer.Type, .. indexer.ParametersList.Select(parameter => parameter.Type)]);
        }
    }

    private static bool HandsView(Constructor constructor, TypeSubstitution closing)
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

            return target is not null && TypeParameterReach.Carried(parameters[index].Type).Count > 0 && HandsView(passed.Item, target, closing);
        });
    }

    private static bool HandsView(Expression argument, IMistType target, TypeSubstitution closing)
    {
        var taken = Present(closing.Apply(target, interner: null));

        return Operands.Selected(argument).Any(value => value switch
        {
            TupleLiteralExpression literal when taken is ITupleType tuple && literal.Elements.Count == tuple.ElementTypes.Count
                => literal.Elements.Zip(tuple.ElementTypes).Any(element => !DynamicOperands.Is(element.First) && HandsView(element.First, element.Second, closing)),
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