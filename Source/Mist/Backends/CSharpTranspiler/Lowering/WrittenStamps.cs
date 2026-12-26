using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// What a use of a type closes stampable type parameters with, in the terms the use is written in: the argument the
/// type gives one, and the arguments given by what its declaration derives from and by the storage that declaration
/// holds, each closed as the use closes the declaration. The place that writes a type registers these
/// (<see cref="StorageStamping"/>), and the CLR closes the registration with whatever that place is itself closed
/// with, so no list of the program's closings is made and none can be cut short. A declaration that reaches itself
/// again is entered once: storage it defaults that way is never finished, and any other deeper value is made by a
/// body, which registers what it writes in turn.
/// </summary>
internal sealed class WrittenStamps
{
    private readonly Dictionary<IMistType, IReadOnlyList<IMistType>> closed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IMistType, IReadOnlyList<IMistType>> held = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MemberType, bool> closing = new(ReferenceEqualityComparer.Instance);
    private readonly TypeInterner interner = new();

    public IReadOnlyList<IMistType> ClosedBy(IMistType written)
    {
        if(!closed.TryGetValue(written, out var arguments))
        {
            var use = new Use(this);
            use.Enter(written);
            arguments = use.Arguments;
            closed[written] = arguments;
        }

        return arguments;
    }

    public IReadOnlyList<IMistType> Held(IMistType argument)
    {
        if(!held.TryGetValue(argument, out var parts))
        {
            var use = new Use(this);
            use.Hold(argument);
            parts = use.Arguments;
            held[argument] = parts;
        }

        return parts;
    }

    private bool Closes(MemberType definition)
    {
        if(closing.TryGetValue(definition, out var known))
        {
            return known;
        }

        var naming = new Dictionary<MemberType, List<MemberType>>(ReferenceEqualityComparer.Instance);
        var reached = new HashSet<MemberType>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<MemberType>([definition]);

        while(pending.TryPop(out var next))
        {
            if(naming.ContainsKey(next))
            {
                continue;
            }

            var named = Named(next).SelectMany(CarrierVisibility.PartsAndSelf).ToList();
            naming[next] = [.. named.Select(Definition).OfType<MemberType>().Where(used => used.DeclarationNode is not null && !closing.ContainsKey(used))];
            naming[next].ForEach(pending.Push);

            if(named.Exists(Stamps) || named.Select(Definition).OfType<MemberType>().Any(used => closing.GetValueOrDefault(used)))
            {
                _ = reached.Add(next);
            }
        }

        for(var grew = true; grew;)
        {
            grew = false;

            foreach(var (user, used) in naming)
            {
                grew |= used.Exists(reached.Contains) && reached.Add(user);
            }
        }

        foreach(var user in naming.Keys)
        {
            closing[user] = reached.Contains(user);
        }

        return closing[definition];
    }

    private static bool Stamps(IMistType type)
    {
        return type is ConstructedType { Definition: IHasTypeParameters generic } && generic.TypeParametersList.Exists(StampInstantiations.IsStamped);
    }

    private static IMistType Definition(IMistType type)
    {
        return (type as ConstructedType)?.Definition ?? type;
    }

    private static IEnumerable<IMistType> Named(MemberType definition)
    {
        IEnumerable<IMistType> named = definition.BaseAbstractTypes;

        if(definition is ConcreteType concrete)
        {
            named = named.Concat(concrete.BaseType is { } parent ? [parent] : []).Concat(concrete.FieldsList.Select(field => field.Type));
        }

        return named.Concat(definition.PropertiesList.Where(property => property.HasBackingStorage).Select(property => property.Type));
    }

    private sealed class Use(WrittenStamps stamps)
    {
        private readonly HashSet<IMistType> entered = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<IMistType> declared = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<IMistType> stored = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<MemberType> declaring = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<MemberType> holding = new(ReferenceEqualityComparer.Instance);

        public List<IMistType> Arguments { get; } = [];

        public void Enter(IMistType written)
        {
            var type = BodyEmitter.Unaliased(written);
            var constructed = type as ConstructedType;

            if(entered.Add(type))
            {
                if(constructed is { Definition: IHasTypeParameters generic })
                {
                    for(var ordinal = 0; ordinal < generic.TypeParametersList.Count && ordinal < constructed.TypeArguments.Count; ordinal++)
                    {
                        if(StampInstantiations.IsStamped(generic.TypeParametersList[ordinal]))
                        {
                            Hold(constructed.TypeArguments[ordinal]);
                        }
                    }
                }

                foreach(var part in constructed is null ? CarrierVisibility.Parts(type) : constructed.TypeArguments)
                {
                    Enter(part);
                }

                if(constructed?.Enclosing is { } enclosing)
                {
                    Enter(enclosing);
                }
            }

            if(Definition(type) is MemberType { DeclarationNode: not null } definition && !declaring.Contains(definition)
                && stamps.Closes(definition) && declared.Add(type))
            {
                var closing = TypeSubstitution.ForReceiver(constructed);
                _ = declaring.Add(definition);

                foreach(var named in Named(definition))
                {
                    Enter(closing.Apply(named, stamps.interner));
                }

                _ = declaring.Remove(definition);
            }
        }

        public void Hold(IMistType argument)
        {
            var type = BodyEmitter.Unaliased(argument);

            if(type is TypeParameter || !stored.Add(type))
            {
                return;
            }

            Arguments.Add(type);
            var definition = Definition(type) as MemberType;

            if(!StampRepresentation.IsStructValue(type) || (definition is not null && !holding.Add(definition)))
            {
                return;
            }

            var layout = ValueStorage.Describe(type);

            foreach(var part in layout.Fields.Select(field => field.Type).Concat(layout.BaseType is { } parent ? [parent] : []))
            {
                Hold(part);
            }

            if(definition is not null)
            {
                _ = holding.Remove(definition);
            }
        }
    }
}