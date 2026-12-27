using Mist.ProgramAnalysis.Rules;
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

    public static bool Inherited(Method method)
    {
        return !method.Modifiers.IsStatic && method is not Constructor;
    }

    public static bool Inherited(Field field)
    {
        return !field.Modifiers.IsStatic;
    }

    public static IEnumerable<IMistType> Contracts(MemberType declaration)
    {
        var concrete = declaration as ConcreteType;
        return declaration.BaseAbstractTypes.Where(type => type != concrete?.DerivedCloneConformance)
            .Concat(concrete?.ConformancesList.Select(mapping => mapping.AbstractType) ?? []);
    }

    public static IEnumerable<T> Preferred<T>(IEnumerable<T> current, IEnumerable<T> inherited, Func<T, object> slot)
    {
        return current.Concat(inherited).DistinctBy(slot, ReferenceEqualityComparer.Instance);
    }

    public static IEnumerable<(object Slot, object? Target)> Answers(IMistType receiver, IEnumerable<AbstractType> inherited,
        Func<MemberType, IEnumerable<AbstractType>>? contracts = null)
    {
        contracts ??= type => Contracts(type).OfType<AbstractType>();
        var declaration = (ConcreteType)PurityJudge.DefinitionOf(receiver);
        var roots = contracts(declaration).Concat(inherited).ToArray();
        if(roots.Length == 0)
        {
            yield break;
        }

        var fillers = ConformanceAnalyzer.Fillers(receiver).ToList();
        var seen = new HashSet<AbstractType>();
        foreach(var root in roots)
        {
            var mapping = declaration.ConformancesList.Find(item => item.AbstractType == root);
            foreach(var answer in bind(root, mapping))
            {
                yield return answer;
            }
        }

        IEnumerable<(object Slot, object? Target)> bind(AbstractType contract, ConformanceDeclaration? mapping)
        {
            if(!seen.Add(contract))
            {
                yield break;
            }

            foreach(var slot in contract.MethodsList)
            {
                var answer = ConformanceAnswers.Method(slot, TypeSubstitution.Empty, fillers, mapping, interner: null, receiver, closing: contract);
                yield return (slot, answer?.Member ?? (slot.Body is not null ? slot : null));
            }

            foreach(var slot in contract.PropertiesList)
            {
                var answer = ConformanceAnswers.Property(slot, TypeSubstitution.Empty, fillers, mapping, interner: null, receiver: receiver, closing: contract);
                yield return (slot, answer?.Member ?? slot);
            }

            foreach(var ancestor in contracts(contract))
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