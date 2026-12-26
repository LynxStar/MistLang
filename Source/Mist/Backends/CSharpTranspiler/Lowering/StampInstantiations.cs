using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The closed types each stampable type parameter is bound to anywhere in the program, read off its
/// constructions and generic calls and carried through forwarding, so a generic body that passes a Box
/// of its own parameter on binds the callee to a Box of whatever its caller chose, a construction no
/// source names. A method answering an abstract slot is bound to whatever the slot is, since a call
/// through the slot runs its body. Stampable parameters are followed, because only a stampable argument
/// reaches one, and so is what closes a struct that keeps a construction factory: that parameter need not
/// be stampable, yet the factory has to build what it is bound to. <see cref="DefaultClosings"/> adds the closings of a
/// struct that declares a default. A body that registers a closing itself can also name its own type parameters, so
/// <see cref="Candidates"/> adds each type as written, those parameters left open.
/// </summary>
internal static class StampInstantiations
{
    private const int Rounds = 16;

    private const int Limit = 256;

    public static IReadOnlyList<IMistType> Close(ProgramModelClass model, IEnumerable<IMistType> elementTypes)
    {
        return Instances(model, [.. elementTypes], open: null);
    }

    public static IReadOnlyList<IMistType> Closings(ProgramModelClass model, IReadOnlyList<IMistType> types, bool keepsLengths = false)
    {
        return Instances(model, types, open: null, follows: _ => true, keepsLengths);
    }

    public static IReadOnlyList<IMistType> Candidates(ProgramModelClass model)
    {
        var parameters = Edges(model).Select(edge => (IMistType)edge.Parameter);
        var open = model.TypeInterner.ConstructedTypes
            .Where(constructed => TypeParameterReach.Collect(constructed).Count > 0 && !AnonymousTypeArguments.HasNoName(constructed));
        var allocated = parameters.Concat(open).ToList();

        // A spelling that only keys an instance reaches no enumerator; a registration that writes one spells it again.
        using var written = TypeNameEmitter.Unsubstituted();
        return ArrayEnumeration.Unreached<IReadOnlyList<IMistType>>(() =>
        [
            .. Instances(model, allocated, open: null),
            .. Instances(model, allocated, new Dictionary<TypeParameter, int>(ReferenceEqualityComparer.Instance))
                .Where(type => TypeParameterReach.Collect(type).Count > 0),
        ]);
    }

    private static List<IMistType> Instances(ProgramModelClass model, IReadOnlyList<IMistType> allocated, Dictionary<TypeParameter, int>? open,
        Func<IMistType, bool>? follows = null, bool keepsLengths = false)
    {
        var admits = DefaultClosings.Admission(model);
        var bindings = Bindings(model, allocated, open, follows ?? StampRepresentation.Supplies, admits, keepsLengths);
        var instances = new Dictionary<string, (string Name, IMistType Type)>(StringComparer.Ordinal);

        var declared = open is null && follows is null
            ? DefaultClosings.Of(model, allocated, Edges(model).Select(edge => edge.Argument))
            : [];

        foreach(var instance in allocated.SelectMany(type => Instantiate(type, bindings, open is not null, admits)).Concat(declared))
        {
            SpikeReport.Stamp(instance);
            var name = TypeNameEmitter.Emit(instance) + Owners(instance, open);
            _ = instances.TryAdd(keepsLengths ? $"{name}|{instance.FullyQualifiedName}" : name, (name, instance));
        }

        var reach = new JointClosings(model);

        return [.. instances.Values.Where(instance => reach.Has(instance.Type)).OrderBy(instance => instance.Name, StringComparer.Ordinal).Select(instance => instance.Type)];
    }

    private static string Owners(IMistType type, Dictionary<TypeParameter, int>? open)
    {
        if(open is null)
        {
            return "";
        }

        var ordinals = TypeParameterReach.Collect(type).Select(parameter =>
        {
            _ = open.TryAdd(parameter, open.Count);
            return open[parameter];
        });

        return $"|{string.Join(",", ordinals)}";
    }

    private static Dictionary<TypeParameter, Dictionary<string, IMistType>> Bindings(
        ProgramModelClass model, IReadOnlyList<IMistType> elementTypes, Dictionary<TypeParameter, int>? open, Func<IMistType, bool> follows, Func<IMistType, bool> admits,
        bool keepsLengths)
    {
        var edges = Edges(model).ToList();
        edges.AddRange(Factored(model, elementTypes.Concat(edges.Select(edge => edge.Argument)).Where(follows)));
        var bindings = new Dictionary<TypeParameter, Dictionary<string, IMistType>>(ReferenceEqualityComparer.Instance);
        var read = new Dictionary<(TypeParameter, IMistType), int>();
        var copied = new CopiedArguments(ClosingFills.Of(model));

        for(var round = 0; round < Rounds; round++)
        {
            var grew = false;

            foreach(var (parameter, argument) in edges)
            {
                var sources = TypeParameterReach.Collect(argument).Distinct().Where(bindings.ContainsKey).ToList();
                var known = sources.Sum(source => bindings[source].Count);
                var isRead = read.TryGetValue((parameter, argument), out var before);

                if((isRead && known == before) || (bindings.TryGetValue(parameter, out var bound) && bound.Count >= Limit))
                {
                    continue;
                }

                read[(parameter, argument)] = known;

                foreach(var instance in Instantiate(argument, bindings, open is not null, admits, sources.Count == 1 ? before : 0).ToList())
                {
                    if(bound is null)
                    {
                        bound = new Dictionary<string, IMistType>(StringComparer.Ordinal);
                        bindings[parameter] = bound;
                    }

                    grew |= bound.Count < Limit && bound.TryAdd(
                        (parameter.IsDependent || parameter.IsPack ? instance.FullyQualifiedName : TypeNameEmitter.Emit(instance) + (keepsLengths || copied.Reach(parameter) ? $"|{instance.FullyQualifiedName}" : "")) + Owners(instance, open), instance);
                }
            }

            if(!grew)
            {
                break;
            }
        }

        return bindings;
    }

    private static IEnumerable<(TypeParameter Parameter, IMistType Argument)> Edges(ProgramModelClass model)
    {
        foreach(var constructed in model.TypeInterner.ConstructedTypes)
        {
            if(constructed.Definition is IHasTypeParameters generic)
            {
                foreach(var edge in Stamped(generic.TypeParametersList, constructed.TypeArguments))
                {
                    yield return edge;
                }
            }
        }

        foreach(var (method, typeArguments) in model.GenericCalls.All())
        {
            foreach(var edge in Stamped(method.TypeParametersList, typeArguments))
            {
                yield return edge;
            }
        }

        foreach(var edge in Answers(model))
        {
            yield return edge;
        }
    }

    private static List<(TypeParameter Parameter, IMistType Argument)> Factored(ProgramModelClass model, IEnumerable<IMistType> sources)
    {
        var pending = new Stack<TypeParameter>(sources.SelectMany(TypeParameterReach.Collect).Where(parameter => !IsStamped(parameter)));
        var found = new List<(TypeParameter, IMistType)>();

        if(pending.Count == 0)
        {
            return found;
        }

        var closings = Fills(model)
            .SelectMany(fill => fill.Parameters.Zip(fill.Arguments))
            .ToLookup(fill => fill.First, fill => fill.Second, (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        var followed = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        while(pending.TryPop(out var parameter))
        {
            if(!followed.Add(parameter))
            {
                continue;
            }

            foreach(var argument in closings[parameter])
            {
                found.Add((parameter, argument));

                foreach(var source in TypeParameterReach.Collect(argument).Where(source => !IsStamped(source)))
                {
                    pending.Push(source);
                }
            }
        }

        return found;
    }

    private static IEnumerable<(IReadOnlyList<TypeParameter> Parameters, IReadOnlyList<IMistType> Arguments)> Fills(ProgramModelClass model)
    {
        return SlotSensitivity.Closings(model, [.. EmittedSources.Bodies(model).Select(root => root.Root)])
            .Select(closing => ((IReadOnlyList<TypeParameter>)closing.Definition.TypeParametersList, closing.Arguments))
            .Concat(SlotRoutes.Answers(model, slot => slot.TypeParametersList.Count > 0)
                .Select(answer => ((IReadOnlyList<TypeParameter>)answer.Answer.TypeParametersList, (IReadOnlyList<IMistType>)answer.Slot.TypeParametersList)));
    }

    internal static bool IsStamped(TypeParameter parameter)
    {
        return (parameter.IsPack || !parameter.IsDependent)
            && parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Stampable);
    }

    private static IEnumerable<(TypeParameter, IMistType)> Answers(ProgramModelClass model)
    {
        var types = EmittedSources.Types(model).ToList();
        var slotted = types.OfType<AbstractType>()
            .Where(abstractType => abstractType.MethodsList.Exists(slot => Stamped(slot.TypeParametersList, slot.TypeParametersList).Any()))
            .ToHashSet(ReferenceEqualityComparer.Instance);

        if(slotted.Count == 0)
        {
            return [];
        }

        return types.OfType<ConcreteType>()
            .SelectMany(concrete => ContextCalls.Answers(concrete, model.TypeInterner))
            .Where(answer => slotted.Contains(answer.Abstract))
            .SelectMany(answer => Stamped(answer.Answer.Member.TypeParametersList, answer.Slot.TypeParametersList));
    }

    private static IEnumerable<(TypeParameter, IMistType)> Stamped(IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments)
    {
        for(var i = 0; i < parameters.Count && i < arguments.Count; i++)
        {
            if(IsStamped(parameters[i]))
            {
                yield return (parameters[i], arguments[i]);
            }
        }
    }

    private static IEnumerable<IMistType> Instantiate(
        IMistType type, Dictionary<TypeParameter, Dictionary<string, IMistType>> bindings, bool keepsOpen, Func<IMistType, bool> admits, int read = 0)
    {
        IEnumerable<TypeSubstitution> substitutions = [TypeSubstitution.Empty];

        foreach(var parameter in TypeParameterReach.Collect(type).Distinct())
        {
            if(!bindings.TryGetValue(parameter, out var bound))
            {
                if(keepsOpen)
                {
                    continue;
                }

                return [];
            }

            substitutions = substitutions.SelectMany(substitution => bound.Values.Select(argument => substitution.With(parameter, argument))
                .Concat(keepsOpen ? [substitution] : []));
        }

        var instances = substitutions.Take(Limit).Skip(read).Select(substitution => substitution.Apply(type, interner: null));
        return type is TypeParameter ? instances : instances.Where(instance => ReferenceEquals(instance, type) || admits(instance));
    }
}