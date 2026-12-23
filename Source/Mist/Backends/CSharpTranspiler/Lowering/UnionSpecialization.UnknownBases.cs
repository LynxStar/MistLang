using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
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
    /// The abstracts a class or struct answers with a member that a copy for a closing holding <c>unknown</c> spells
    /// <c>dynamic</c>, whether the copy is its own or that of a base it inherits the member from. One C# interface for every
    /// closing spells that slot with the nominal closing, which the member then does not answer, while a copy of the
    /// abstract spells it as the member does.
    /// </summary>
    private static IEnumerable<MemberType> AbstractsRespelled(IMistType conformer, HashSet<MemberType> copied)
    {
        if(SlotLift.Definition(conformer) is not ConcreteType { Assembly.Kind: not MistAssemblyKind.Ambient } declared
            || SlotLift.Reached(declared).ToList() is not { Count: > 0 } listed)
        {
            return [];
        }

        var chain = ConformanceAnalyzer.ReceiverChain(conformer).ToList();
        if(!chain.Exists(each => copied.Contains(each.Type) && TypeParameterOccurrences.BearsUnknown(each.Reached)))
        {
            return [];
        }

        var closing = TypeSubstitution.ForReceiver(conformer as ConstructedType);
        var members = chain.Where(each => copied.Contains(each.Type))
            .SelectMany(each => Signatures(each.Type, inherited: !ReferenceEquals(each.Type, declared)).Select(member => (member.Name, Types: Closed(member.Types, each.Substitution))))
            .ToLookup(member => (member.Name, member.Types.Count), member => member.Types);
        using var closed = TypeNameEmitter.Substituting(closing);

        return [.. AbstractInheritance.Reached(listed, interner: null)
            .Where(each => each.Definition.Assembly.Kind is MistAssemblyKind.Self or MistAssemblyKind.Reference
                && Signatures(each.Definition).Any(slot => members[(slot.Name, slot.Types.Count)]
                    .Any(member => IsRespelled(slot.Types, Closed(Closed(slot.Types, each.Substitution), closing), member))))
            .Select(each => each.Definition)];
    }

    private static bool IsRespelled(IReadOnlyList<IMistType> written, IReadOnlyList<IMistType> slot, IReadOnlyList<IMistType> member)
    {
        return slot.Zip(member).All(pair => SlotSignatures.Agree(pair.First, pair.Second)
                || TypeParameterOccurrences.In(pair.First).Any() || TypeParameterOccurrences.In(pair.Second).Any())
            && written.Zip(slot, member).Any(each => !TypeParameterOccurrences.BearsUnknown(each.First)
                && DynamicOperands.Respells(each.Second) && DynamicOperands.Respells(each.Third));
    }

    private static List<IMistType> Closed(IReadOnlyList<IMistType> types, TypeSubstitution closing)
    {
        return [.. types.Select(type => closing.Apply(type, interner: null))];
    }

    private static IEnumerable<(string Name, IReadOnlyList<IMistType> Types)> Signatures(MemberType type, bool inherited = false)
    {
        foreach(var method in type.MethodsList.Where(method => answers(method.Modifiers)))
        {
            yield return (method.Name, [method.ReturnType, .. method.ParametersList.Select(parameter => parameter.Type)]);
        }

        foreach(var property in type.PropertiesList.Where(property => answers(property.Modifiers)))
        {
            yield return (property.Name, [property.Type]);
        }

        foreach(var indexer in type.IndexersList.Where(indexer => answers(indexer.Modifiers)))
        {
            yield return ("this", [indexer.Type, .. indexer.ParametersList.Select(parameter => parameter.Type)]);
        }

        bool answers(MemberModifiers modifiers)
        {
            return !inherited || modifiers is { Accessibility: Accessibility.Public, IsStatic: false };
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