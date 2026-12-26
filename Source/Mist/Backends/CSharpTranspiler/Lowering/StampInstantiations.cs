using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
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
/// through the slot runs its body. Every parameter is followed. The list is cut at <see cref="Limit"/>
/// closings and <see cref="Rounds"/> rounds, so it serves only questions a missing closing answers safely.
/// The declared default of an array element is not one of them: <see cref="WrittenStamps"/> answers that
/// without a list.
/// </summary>
internal static class StampInstantiations
{
    private const int Rounds = 16;

    private const int Limit = 256;

    public static IReadOnlyList<IMistType> Closings(ProgramModelClass model, IReadOnlyList<IMistType> types, bool keepsLengths = false)
    {
        var admits = DefaultClosings.Admission(model);
        var bindings = Bindings(model, types, admits, keepsLengths);
        var instances = new Dictionary<string, (string Name, IMistType Type)>(StringComparer.Ordinal);

        foreach(var instance in types.SelectMany(type => Instantiate(type, bindings, admits)))
        {
            var name = TypeNameEmitter.Emit(instance);
            _ = instances.TryAdd(keepsLengths ? $"{name}|{instance.FullyQualifiedName}" : name, (name, instance));
        }

        var reach = new JointClosings(model);

        return [.. instances.Values.Where(instance => reach.Has(instance.Type)).OrderBy(instance => instance.Name, StringComparer.Ordinal).Select(instance => instance.Type)];
    }

    private static Dictionary<TypeParameter, Dictionary<string, IMistType>> Bindings(
        ProgramModelClass model, IReadOnlyList<IMistType> elementTypes, Func<IMistType, bool> admits, bool keepsLengths)
    {
        var edges = Edges(model).ToList();
        edges.AddRange(Factored(model, elementTypes.Concat(edges.Select(edge => edge.Argument))));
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

                foreach(var instance in Instantiate(argument, bindings, admits, sources.Count == 1 ? before : 0).ToList())
                {
                    if(bound is null)
                    {
                        bound = new Dictionary<string, IMistType>(StringComparer.Ordinal);
                        bindings[parameter] = bound;
                    }

                    grew |= bound.Count < Limit && bound.TryAdd(
                        parameter.IsDependent || parameter.IsPack ? instance.FullyQualifiedName : TypeNameEmitter.Emit(instance) + (keepsLengths || copied.Reach(parameter) ? $"|{instance.FullyQualifiedName}" : ""), instance);
                }
            }

            if(!grew)
            {
                break;
            }
        }

        return bindings;
    }

    internal static IEnumerable<(TypeParameter Parameter, IMistType Argument)> Edges(ProgramModelClass model)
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
        IMistType type, Dictionary<TypeParameter, Dictionary<string, IMistType>> bindings, Func<IMistType, bool> admits, int read = 0)
    {
        IEnumerable<TypeSubstitution> substitutions = [TypeSubstitution.Empty];

        foreach(var parameter in TypeParameterReach.Collect(type).Distinct())
        {
            if(!bindings.TryGetValue(parameter, out var bound))
            {
                return [];
            }

            substitutions = substitutions.SelectMany(substitution => bound.Values.Select(argument => substitution.With(parameter, argument)));
        }

        var instances = substitutions.Take(Limit).Skip(read).Select(substitution => substitution.Apply(type, interner: null));
        return type is TypeParameter ? instances : instances.Where(instance => ReferenceEquals(instance, type) || admits(instance));
    }
}