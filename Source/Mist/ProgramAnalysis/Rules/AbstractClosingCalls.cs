using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class AbstractClosingCalls
{
    public static (AbstractType Definition, IReadOnlyList<ConstructedType> Closings)? Judge(CloneDerivation clones, Method method, IMistType? held)
    {
        var member = method.SourceDeclaration ?? method;
        if(member.DeclaringType is not AbstractType owner || held is null
            || (owner.BaseAbstractTypes.Count == 0 && !owner.TypeParametersList.Exists(parameter => parameter.IsDependent)))
        {
            return null;
        }

        var identity = new ClosingIdentity();
        var reached = Reached(held, identity).ToList();
        var families = reached.OfType<ConstructedType>()
            .Where(closing => closing.Definition is AbstractType { TypeParametersList: var parameters } && parameters.Exists(parameter => parameter.IsDependent))
            .GroupBy(closing => (AbstractType)closing.Definition)
            .Where(family => family.Skip(1).Any())
            .OrderByDescending(family => ReferenceEquals(family.Key, owner))
            .ToList();
        if(families.Count == 0)
        {
            return null;
        }

        var concrete = reached.FirstOrDefault(type => Definition(type) is ConcreteType);
        // Defaults found only through a class can fill only their own abstract's slots.
        var abstractReceivers = concrete is null ? reached : Reached(held, identity, abstractOnly: true).ToList();
        var branches = Branches(member.Name, abstractReceivers, identity).ToList();
        var fillers = concrete is null ? [] : ConformanceAnalyzer.Fillers(concrete).ToList();

        foreach(var family in families)
        {
            var ownsSlot = ReferenceEquals(family.Key, owner);
            if(ownsSlot && member.Body is null && abstractReceivers.Count == 0)
            {
                continue;
            }

            var closings = family.ToList();
            var slots = ownsSlot ? [member] : family.Key.MethodsList
                .Where(slot => slot.Name == member.Name && !slot.Modifiers.IsStatic).ToList();

            foreach(var slot in slots)
            {
                if(!ownsSlot && !closings.Any(closing => branches.Exists(branch => ReferenceEquals(branch.Method, member) && branch.Answers(clones, slot, closing, identity))))
                {
                    continue;
                }

                if(HaveDifferentAnswers(clones, slot, closings, branches, fillers, identity))
                {
                    return (family.Key, closings);
                }
            }
        }

        return null;
    }

    private static bool HaveDifferentAnswers(CloneDerivation clones,
        Method slot, List<ConstructedType> closings, List<Branch> branches,
        List<ConformanceAnalyzer.Filler> fillers, ClosingIdentity identity)
    {
        return closings.SelectMany(answers).Distinct().Skip(1).Any();

        IEnumerable<(Method Member, int? Receiver)> answers(ConstructedType closing)
        {
            if(ConformanceAnswers.Method(clones, slot, TypeSubstitution.ForReceiver(closing), fillers, mappings: null, interner: null) is { } answer
                && (answer.Member.SourceDeclaration ?? answer.Member) is var declaration && !ReferenceEquals(declaration, slot))
            {
                return [(declaration, null)];
            }

            var inherited = branches.FindAll(branch => branch.Answers(clones, slot, closing, identity));
            return inherited.Count == 0
                ? [(slot, identity.Of(closing))]
                : inherited.Where(branch => !inherited.Exists(nearer => nearer.Bases.Contains(branch.Receiver)))
                    .Select(branch => (branch.Method, (int?)branch.Receiver));
        }
    }

    private static IEnumerable<Branch> Branches(string name, IEnumerable<IMistType> reached, ClosingIdentity identity)
    {
        foreach(var type in reached)
        {
            if(Definition(type) is not AbstractType { BaseAbstractTypes.Count: > 0 } definition)
            {
                continue;
            }

            var methods = definition.MethodsList.FindAll(method => method.Name == name && !method.Modifiers.IsStatic);
            if(methods.Count == 0)
            {
                continue;
            }

            var bases = Reached(type, identity).Skip(1).Select(identity.Of).ToHashSet();
            var substitution = TypeSubstitution.ForReceiver(type as ConstructedType);

            foreach(var method in methods)
            {
                yield return new Branch(method, identity.Of(type), substitution, bases);
            }
        }
    }

    private static IEnumerable<IMistType> Reached(IMistType held, ClosingIdentity identity, bool abstractOnly = false)
    {
        var seen = new HashSet<int>();
        var path = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        return visit(held);

        IEnumerable<IMistType> visit(IMistType type)
        {
            var receiver = SlotReads.Receiving(type);
            var definition = Definition(receiver);
            if((abstractOnly && definition is ConcreteType) || path.Contains(definition) || !seen.Add(identity.Of(receiver)))
            {
                yield break;
            }

            _ = path.Add(definition);
            if(receiver is MemberType or ConstructedType)
            {
                yield return receiver;
            }

            var bases = receiver is TypeParameter parameter
                ? parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType)
                : ConversionRelation.Bases(receiver);
            foreach(var inherited in bases.SelectMany(visit))
            {
                yield return inherited;
            }

            _ = path.Remove(definition);
        }
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private sealed record Branch(Method Method, int Receiver, TypeSubstitution Substitution, HashSet<int> Bases)
    {
        public bool Answers(CloneDerivation clones, Method slot, ConstructedType closing, ClosingIdentity identity)
        {
            return Bases.Contains(identity.Of(closing))
                && SlotSignatures.Answers(clones, slot, Method, TypeSubstitution.ForReceiver(closing), Substitution, interner: null);
        }
    }
}