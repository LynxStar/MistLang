using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The generic slots of the program's abstracts with the members that answer them. A slot and its answers
/// have to agree on whether they are written per instance, but a default body lets C# compile the program
/// either way, so those are joined only when every copy the join asks for can be written. A member that
/// answers several slots loses its generic form for all of them at once, so its slots join together or not at all.
/// </summary>
internal sealed class DispatchedMethods
{
    private readonly List<ConcreteType> concretes;
    private readonly ILookup<Method, (Method Filler, ConcreteType Type)> answers;
    private readonly ILookup<Method, Method> slots;
    private readonly HashSet<Method> related;
    private readonly IReadOnlyDictionary<TypeParameter, Method> owners;

    public DispatchedMethods(ProgramModelClass model, IReadOnlyDictionary<TypeParameter, Method> owners)
    {
        this.owners = owners;
        concretes = [.. EmittedSources.Types(model).OfType<ConcreteType>()];
        answers = concretes
            .SelectMany(type => SlotFillers.Answers(EmissionFlow.Graphs.Clones, type, method => method.TypeParametersList.Count > 0 && SlotFillers.IsDispatched(method))
                .Select(pair => (pair.Slot, Filler: Source(pair.Filler), Type: type)))
            .ToLookup(answer => answer.Slot, answer => (answer.Filler, answer.Type));
        slots = answers.SelectMany(group => group.Select(answer => (Slot: group.Key, answer.Filler)))
            .Where(pair => !ReferenceEquals(pair.Slot, pair.Filler)).Distinct().ToLookup(pair => pair.Filler, pair => pair.Slot);
        related = [.. answers.Select(group => group.Key), .. answers.SelectMany(group => group.Select(answer => answer.Filler))];
    }

    public IReadOnlyList<Method> NamedSlots(Method method)
    {
        return SlotFillers.IsDispatched(method) ? [method] : [.. slots[method].Where(slot => slot.Name == method.Name)];
    }

    public bool NamesAlone(Method slot)
    {
        return !slots[slot].Any() && Fillers(slot).All(filler => NamedSlots(filler).Count <= 1);
    }

    public IEnumerable<Method> Fillers(Method slot)
    {
        return answers[slot].Select(answer => answer.Filler).Where(filler => !ReferenceEquals(filler, slot)).Distinct();
    }

    public void RequireSeeded(HashSet<Method> required)
    {
        required.UnionWith(required.Where(SlotFillers.IsSlot).SelectMany(Fillers).ToList());
    }

    public bool Require(HashSet<Method> required, ILookup<Method, IReadOnlyList<IMistType>> uses)
    {
        var before = required.Count;
        foreach(var slot in answers.Select(group => group.Key))
        {
            var fillers = Fillers(slot).ToList();
            if(!required.Contains(slot) && !fillers.Exists(required.Contains))
            {
                continue;
            }

            if(SlotFillers.IsSlot(slot))
            {
                _ = required.Add(slot);
                required.UnionWith(uses.Contains(slot) ? fillers : []);
            }
            else if(uses.Contains(slot) && !(required.Contains(slot) && fillers.TrueForAll(required.Contains))
                && Joined(slot, required, uses) is { } joined && Settles(joined, uses))
            {
                required.UnionWith(joined);
            }
        }

        return required.Count != before;
    }

    private HashSet<Method>? Joined(Method slot, HashSet<Method> required, ILookup<Method, IReadOnlyList<IMistType>> uses)
    {
        var joined = new HashSet<Method> { slot };
        var pending = new Queue<Method>(joined);

        while(pending.TryDequeue(out var method))
        {
            var answered = required.Contains(method) ? [] : slots[method].ToList();
            if(answered.Exists(other => other.DeclaringType is DeclaredType { Assembly.HasMistSource: false }))
            {
                return null;
            }

            foreach(var next in answered.Where(uses.Contains).Concat(uses.Contains(method) ? Fillers(method) : []).Where(joined.Add))
            {
                pending.Enqueue(next);
            }
        }

        return joined;
    }

    private bool Settles(HashSet<Method> joined, ILookup<Method, IReadOnlyList<IMistType>> uses)
    {
        return Closings(joined, uses) is var (closings, declaring)
            && closings.TrueForAll(closing => declaring.All(type => CopyVisibility.Admits(type, closing)));
    }

    private (List<IMistType> Closings, HashSet<MemberType> Declaring)? Closings(HashSet<Method> joined, ILookup<Method, IReadOnlyList<IMistType>> uses)
    {
        var closings = new List<IMistType>();
        var declaring = joined.SelectMany(method => answers[method]).Select(answer => (MemberType)answer.Type).ToHashSet();
        var reached = joined.ToHashSet();
        var pending = new Queue<Method>(reached);

        while(pending.TryDequeue(out var method))
        {
            if(method.DeclaringType is not MemberType type)
            {
                return null;
            }

            _ = declaring.Add(type);
            declaring.UnionWith(SlotFillers.IsDispatched(method) ? Conformers(type) : []);
            foreach(var argument in uses[method].SelectMany(arguments => arguments))
            {
                if(TypeParameterReach.Carried(argument).Count == 0)
                {
                    closings.Add(argument);
                }
                else if(argument is not TypeParameter parameter || !owners.TryGetValue(parameter, out var caller))
                {
                    return null;
                }
                else if(reached.Add(caller))
                {
                    if(caller.DeclaringBlock is not null || related.Contains(caller))
                    {
                        return null;
                    }

                    pending.Enqueue(caller);
                }
            }
        }

        return (closings, declaring);
    }

    private IEnumerable<ConcreteType> Conformers(MemberType contract)
    {
        return concretes.Where(type => AbstractInheritance.Reached(type.BaseAbstractTypes, interner: null)
            .Any(reached => ReferenceEquals(reached.Definition, contract)));
    }

    private static Method Source(Method method)
    {
        return method.SourceDeclaration ?? method;
    }
}