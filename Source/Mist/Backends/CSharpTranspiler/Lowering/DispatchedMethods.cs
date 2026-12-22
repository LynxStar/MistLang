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
/// either way, so those are joined only when every copy the join asks for can be written.
/// </summary>
internal sealed class DispatchedMethods
{
    private readonly List<ConcreteType> concretes;
    private readonly ILookup<Method, (Method Filler, ConcreteType Type)> answers;
    private readonly HashSet<Method> related;
    private readonly IReadOnlyDictionary<TypeParameter, Method> owners;
    private readonly Dictionary<Method, bool> settled = [];

    public DispatchedMethods(ProgramModelClass model, IReadOnlyDictionary<TypeParameter, Method> owners)
    {
        this.owners = owners;
        concretes = [.. SourceTypes.Of(model).OfType<ConcreteType>()];
        answers = concretes
            .SelectMany(type => SlotFillers.Answers(type, method => method.TypeParametersList.Count > 0 && SlotFillers.IsDispatched(method))
                .Select(pair => (pair.Slot, Filler: Source(pair.Filler), Type: type)))
            .ToLookup(answer => answer.Slot, answer => (answer.Filler, answer.Type));
        related = [.. answers.Select(group => group.Key), .. answers.SelectMany(group => group.Select(answer => answer.Filler))];
    }

    public IEnumerable<Method> Fillers(Method slot)
    {
        return answers[slot].Select(answer => answer.Filler).Where(filler => !ReferenceEquals(filler, slot)).Distinct();
    }

    public void RequireSeeded(HashSet<Method> required)
    {
        required.UnionWith(required.Where(SlotFillers.IsSlot).SelectMany(Fillers).ToList());
    }

    public void Require(HashSet<Method> required, ILookup<Method, IReadOnlyList<IMistType>> uses)
    {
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
            else if(fillers.Count > 0 && Settles(slot, uses))
            {
                _ = required.Add(slot);
                required.UnionWith(fillers);
            }
        }
    }

    private bool Settles(Method slot, ILookup<Method, IReadOnlyList<IMistType>> uses)
    {
        if(!settled.TryGetValue(slot, out var settles))
        {
            settled[slot] = settles = uses.Contains(slot) && Closings(slot, uses) is var (closings, declaring)
                && closings.TrueForAll(closing => declaring.All(type => CopyVisibility.Exposes(type, closing)));
        }

        return settles;
    }

    private (List<IMistType> Closings, HashSet<MemberType> Declaring)? Closings(Method slot, ILookup<Method, IReadOnlyList<IMistType>> uses)
    {
        var closings = new List<IMistType>();
        var declaring = answers[slot].Select(answer => (MemberType)answer.Type).ToHashSet();
        var reached = Fillers(slot).Prepend(slot).ToHashSet();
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