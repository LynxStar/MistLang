using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class MemberInheritance
{
    public static IMistType? DeclaringReceiver(IMistType receiver, MemberType? declaring)
    {
        return ConformanceAnalyzer.ReceiverChain(receiver).FirstOrDefault(link => link.Type == declaring).Reached;
    }

    public static IMistType? StaticReceiver(IMistType receiver, MemberType? declaring)
    {
        if(PurityJudge.DefinitionOf(receiver) == declaring)
        {
            return receiver;
        }

        if(PurityJudge.DefinitionOf(receiver) is ConcreteType { CloneSourceType: { } source } && PurityJudge.DefinitionOf(source) == declaring)
        {
            return TypeSubstitution.ForReceiver(receiver as ConstructedType).Apply(source, null);
        }

        return DeclaringReceiver(receiver, declaring);
    }

    public static bool Inherited(Method method)
    {
        return !method.Modifiers.IsStatic && method is not Constructor;
    }

    public static bool Inherited(Field field)
    {
        return !field.Modifiers.IsStatic;
    }

    public static IEnumerable<IMistType> Contracts(IMistType owner)
    {
        var declaration = (MemberType)PurityJudge.DefinitionOf(owner);
        var closing = TypeSubstitution.ForReceiver(owner as ConstructedType);
        var concrete = declaration as ConcreteType;
        return declaration.BaseAbstractTypes.Where(type => type != concrete?.DerivedCloneConformance)
            .Concat(concrete?.ConformancesList.Select(mapping => mapping.AbstractType) ?? [])
            .Select(contract => closing.Apply(contract, interner: null));
    }

    public static IEnumerable<T> Preferred<T, TSlot>(IEnumerable<T> current, IEnumerable<T> inherited, Func<T, TSlot> slot)
    {
        return current.Concat(inherited).DistinctBy(slot);
    }

    public static IMistType? SelectedClosing(AbstractType contract, IMistType? selected, Method callee, TypeSubstitution call, TypeSubstitution caller)
    {
        return selected ?? callee.DefaultClosing ?? call.EnclosingInstantiation(contract, null) ?? caller.EnclosingInstantiation(contract, null);
    }

    public static IMistType? ContractOf(IMistType receiver, AbstractType contract, IMistType? selected)
    {
        if(PurityJudge.DefinitionOf(receiver) == contract)
        {
            return receiver;
        }

        if(selected is not null && PurityJudge.DefinitionOf(selected) == contract)
        {
            return selected;
        }

        var reached = PurityJudge.DefinitionOf(receiver) is AbstractType
            ? AbstractInheritance.Reached([receiver], null).Where(each => each.Definition == contract).Select(each => each.Type)
            : QualifiedAnswers.Reached(receiver).Where(each => each.Abstract == contract).Select(each => each.Closing);
        return reached.Distinct(Defaultability.ClosingComparer).Take(2).ToArray() is [var only] ? only : null;
    }

    public static object? Accessor(CloneDerivation clones, IMistType receiver, object member)
    {
        var owner = member is Property property ? property.DeclaringType : ((Indexer)member).DeclaringType;
        if(owner is not AbstractType contract)
        {
            return member;
        }

        var closing = ContractOf(receiver, contract, null);
        return closing is null ? null : Answers(clones, receiver, [closing])
            .FirstOrDefault(answer => answer.Slot == member && Defaultability.ClosingComparer.Equals(answer.Closing, closing)).Target;
    }

    public static IEnumerable<(IMistType Closing, object Slot, object? Target)> Answers(CloneDerivation clones, IMistType receiver, IEnumerable<IMistType> inherited,
        Func<IMistType, IEnumerable<IMistType>>? contracts = null)
    {
        contracts ??= Contracts;
        var declaration = (ConcreteType)PurityJudge.DefinitionOf(receiver);
        var roots = contracts(receiver).Concat(inherited).ToArray();
        if(roots.Length == 0)
        {
            yield break;
        }

        var chain = TypeSubstitution.ForReceiver(receiver as ConstructedType);
        var fillers = ConformanceAnalyzer.Fillers(receiver).ToList();
        var seen = new HashSet<IMistType>(Defaultability.ClosingComparer);
        foreach(var root in roots)
        {
            var mapping = declaration.ConformancesList.Find(item => Defaultability.ClosingComparer.Equals(chain.Apply(item.AbstractType, null), root));
            foreach(var answer in bind(root, mapping))
            {
                yield return answer;
            }
        }

        IEnumerable<(IMistType Closing, object Slot, object? Target)> bind(IMistType closing, ConformanceDeclaration? mapping)
        {
            if(!seen.Add(closing) || PurityJudge.DefinitionOf(closing) is not AbstractType contract)
            {
                yield break;
            }

            var substitution = TypeSubstitution.ForReceiver(closing as ConstructedType);
            if(closing is ConstructedType constructed)
            {
                foreach(var slot in RuntimeValues.StoredSlots(contract, constructed))
                {
                    yield return (closing, slot, slot);
                }
            }

            foreach(var slot in contract.MethodsList.Where(method => !method.Modifiers.IsStatic))
            {
                var answer = ConformanceAnswers.Method(clones, slot, substitution, fillers, mapping, interner: null, receiver, closing);
                if(answer is null && receiver is ConstructedType && ValuePack.FlattenedSlot(slot.ParametersList) is not null)
                {
                    foreach(var link in QualifiedAnswers.Reached(declaration).Where(link => link.Abstract == contract
                        && Defaultability.ClosingComparer.Equals(chain.Apply(link.Closing, null), closing)))
                    {
                        answer = ConformanceAnswers.Method(clones, slot, link.Substitution, ConformanceAnalyzer.Fillers(declaration).ToList(),
                            link.Conformance, interner: null, declaration, link.Closing);
                        if(answer is not null)
                        {
                            break;
                        }
                    }
                }

                yield return (closing, slot, answer?.Member ?? (slot.Body is not null ? slot : null));
            }

            foreach(var slot in contract.PropertiesList.Where(property => !property.Modifiers.IsStatic))
            {
                var answer = ConformanceAnswers.Property(clones, slot, substitution, fillers, mapping, interner: null, receiver: receiver, closing: closing);
                yield return (closing, slot, answer?.Member ?? slot);
            }

            foreach(var slot in contract.IndexersList)
            {
                yield return (closing, slot, ConformanceAnswers.Indexer(slot, substitution, fillers, interner: null) ?? slot);
            }

            foreach(var ancestor in contracts(closing))
            {
                foreach(var answer in bind(ancestor, mapping))
                {
                    yield return answer;
                }
            }
        }
    }

    // A default keeps the bindings of the first concrete receiver that took its body, even across a later replacement.
    public static IMistType Writer(IMistType receiver, MemberType? declaring, object member,
        IEnumerable<(IMistType Owner, IEnumerable<object> Targets)> ancestors)
    {
        var writer = receiver;
        foreach(var (owner, targets) in ancestors)
        {
            if(declaring is AbstractType)
            {
                if(targets.Contains(member, ReferenceEqualityComparer.Instance))
                {
                    writer = owner;
                }
            }
            else if(declaring == PurityJudge.DefinitionOf(writer))
            {
                break;
            }
            else
            {
                writer = owner;
            }
        }

        return writer;
    }
}