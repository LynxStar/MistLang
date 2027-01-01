using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// CLR interface callbacks run Mist members from runtime code absent from the model.
/// Rules judging a scope's effects must include those calls.
/// </summary>
internal static class ClrCallbacks
{
    public static bool RunsAtOnce(Method method, MistType? declaringType)
    {
        return MistType.StripArity(ClassType.Unprojected(declaringType ?? method.DeclaringBlock?.ResolvedReceiverType as MistType)?.FullyQualifiedName ?? "") switch
        {
            "Standard.List" or "System.Collections.Generic.List" or "System.Array" => method is not Constructor,
            "Standard.Array" => true,
            "System.Exception" => method.Name is "Catch",
            "System.Linq.Enumerable" => PurityJudge.DefinitionOf(method.ReturnType) is not AbstractType,
            _ => false,
        };
    }

    public static Method? ObjectFormatterOf(IMistType receiver, TypeInterner interner)
    {
        foreach(var (owner, _, _) in ConformanceAnalyzer.ReceiverChain(Ancestry.Unwrap(receiver)))
        {
            if(!owner.IsIntrinsic && owner.MethodsList.Exists(method => method.ImplementedClosing is null && IsParameterlessToString(method))
                && NativeSlotFills.Of(owner, interner).FirstOrDefault(fill => fill.Slot.Member is Method slot && IsObjectToStringSlot(slot, fill.Ancestor))
                    is { Filler.Member: Method answer })
            {
                return answer;
            }
        }

        return null;
    }

    private static bool IsObjectToStringSlot(Method slot, ConcreteType declaring)
    {
        return IsParameterlessToString(slot)
            && ConformanceAnalyzer.ReceiverChain(declaring).Select(entry => entry.Type)
                .FirstOrDefault(type => type.MethodsList.Exists(method => method.IsNativeNewSlot && IsParameterlessToString(method)))
                ?.FullyQualifiedName == "System.Object";
    }

    private static bool IsParameterlessToString(Method method)
    {
        return method is { Name: "ToString", Modifiers.IsStatic: false, ParametersList.Count: 0, TypeParametersList.Count: 0 };
    }

    public static Method? FormattableImplementation(CloneDerivation clones, IMistType receiver)
    {
        receiver = Ancestry.Unwrap(receiver);
        if(PurityJudge.DefinitionOf(receiver) is not ConcreteType concrete)
        {
            return FormatterSlotOf(receiver, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
        }

        if(concrete.IsIntrinsic)
        {
            return null;
        }

        Method? slot = null;
        // A method that hides an inherited implementation only answers the slot if the type reimplements the interface.
        foreach(var (owner, _, closing) in ConformanceAnalyzer.ReceiverChain(receiver))
        {
            slot ??= FormatterSlot(InterfacesOf(owner));
            if(slot is null)
            {
                continue;
            }

            var mapped = owner.ConformancesList
                .Where(conformance => !owner.BaseAbstractTypes.Contains(conformance.AbstractType))
                .SelectMany(conformance => conformance.Mappings).OfType<MethodMapping>()
                .FirstOrDefault(mapping => ReferenceEquals(mapping.Target, slot));
            if(mapped is not null)
            {
                return mapped.Source;
            }

            var candidates = owner.MethodsList.Where(method => method.Name == slot.Name && !method.Modifiers.IsStatic
                && SlotSignatures.Answers(clones, slot, method, TypeSubstitution.Empty, closing, interner: null));
            var qualified = candidates.FirstOrDefault(method => method.ImplementedClosing is { } named
                && ReferenceEquals(PurityJudge.DefinitionOf(named), slot.DeclaringType));
            if((qualified ?? candidates.FirstOrDefault(method => method.ImplementedClosing is null
                && method.Modifiers.Accessibility == Accessibility.Public)) is { } answer)
            {
                return answer;
            }
        }

        return null;
    }

    private static Method? FormatterSlotOf(IMistType type, HashSet<IMistType> visited)
    {
        type = Ancestry.Unwrap(type);
        if(!visited.Add(type))
        {
            return null;
        }

        return type switch
        {
            TypeParameter parameter => parameter.ConstraintsList.OfType<TypeConstraint>()
                .Select(constraint => FormatterSlotOf(constraint.ConstraintType, visited)).FirstOrDefault(slot => slot is not null),
            _ when PurityJudge.DefinitionOf(type) is ConcreteType => FormatterSlot(
                ConformanceAnalyzer.ReceiverChain(type).SelectMany(entry => InterfacesOf(entry.Type))),
            _ => FormatterSlot([type]),
        };
    }

    private static IEnumerable<IMistType> InterfacesOf(ConcreteType owner)
    {
        return owner.BaseAbstractTypes.Concat(owner.ConformancesList.Select(conformance => conformance.AbstractType));
    }

    private static Method? FormatterSlot(IEnumerable<IMistType> bounds)
    {
        var contract = AbstractInheritance.Reached(bounds, interner: null)
            .FirstOrDefault(entry => entry.Definition.FullyQualifiedName == "System.IFormattable").Definition;
        return contract?.MethodsList.Find(method => method.Name == "ToString" && method.ParametersList.Count == 2);
    }

    public static bool Implements(IMistType type, string contract)
    {
        var visited = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);

        for(var current = Concrete(type); current is not null; current = current.BaseType is { } baseType ? Concrete(baseType) : null)
        {
            var reached = current.BaseAbstractTypes.Cast<IMistType>().Concat(current.ConformancesList.Select(conformance => conformance.AbstractType));

            if(reached.Any(abstractType => Reaches(abstractType, contract, visited)))
            {
                return true;
            }
        }

        return false;
    }

    public static Method? Answering(IMistType type, string name, int arity)
    {
        for(var current = Concrete(type); current is not null; current = current.BaseType is { } baseType ? Concrete(baseType) : null)
        {
            var mapped = current.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<MethodMapping>()
                .FirstOrDefault(mapping => mapping.TargetName == name && mapping.Source.ParametersList.Count == arity);

            if((mapped?.Source ?? current.MethodsList.Find(method => method.Name == name && method.ParametersList.Count == arity && !method.Modifiers.IsStatic)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    public static Method? DisposeOf(ForEachStatement loop)
    {
        return loop.GetEnumerator is { ReturnType: var enumerator } && Implements(enumerator, "System.IDisposable")
            ? Answering(enumerator, "Dispose", 0)
            : null;
    }

    public static bool IsUnrecorded(ForEachStatement loop)
    {
        return loop.GetEnumerator is null
            && Indexability.ArrayElement(loop.Collection.Type) is null
            && PurityJudge.DefinitionOf(loop.Collection.Type) is ConcreteType { IsIntrinsic: false } or AbstractType;
    }

    private static ConcreteType? Concrete(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is ConcreteType { IsIntrinsic: false } concrete ? concrete : null;
    }

    private static bool Reaches(IMistType abstractType, string contract, HashSet<IMistType> visited)
    {
        if(PurityJudge.DefinitionOf(abstractType) is not AbstractType definition || !visited.Add(definition))
        {
            return false;
        }

        return MistType.StripArity(definition.FullyQualifiedName) == contract
            || definition.BaseAbstractTypes.Any(inherited => Reaches(inherited, contract, visited));
    }
}