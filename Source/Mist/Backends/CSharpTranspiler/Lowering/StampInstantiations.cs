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
/// reaches one, and so is what closes a struct that keeps a construction factory or declares a default: that parameter
/// need not be stampable, yet the registered default is the one of the struct it closes. A generic that nests itself has
/// no finite list of closings, so one followed for a declared default alone stops at <see cref="Nesting"/> levels, and
/// it is never followed to a captured value its C# name would spell, which only the capturing body can name. A body that registers a
/// closing itself can also name its own type parameters, so <see cref="Candidates"/> adds each type as written, those
/// parameters left open.
/// </summary>
internal static class StampInstantiations
{
    private const int Rounds = 16;

    private const int Limit = 256;

    private const int Nesting = 6;

    public static IReadOnlyList<IMistType> Close(ProgramModelClass model, IEnumerable<IMistType> elementTypes)
    {
        return Instances(model, [.. elementTypes], open: null);
    }

    public static IReadOnlyList<IMistType> Closings(ProgramModelClass model, IReadOnlyList<IMistType> types)
    {
        return Instances(model, types, open: null, follows: _ => true);
    }

    public static IReadOnlyList<IMistType> Candidates(ProgramModelClass model)
    {
        var parameters = Edges(model).Select(edge => (IMistType)edge.Parameter);
        var open = model.TypeInterner.ConstructedTypes
            .Where(constructed => TypeParameterReach.Collect(constructed).Count > 0 && !AnonymousTypeArguments.HasNoName(constructed));
        var allocated = parameters.Concat(open).ToList();

        // A spelling that only keys an open instance reaches no enumerator; a registration that writes one spells it again.
        var partly = ArrayEnumeration.Unreached(() => Instances(model, allocated, new Dictionary<TypeParameter, int>(ReferenceEqualityComparer.Instance)));
        return [.. Instances(model, allocated, open: null), .. partly.Where(type => TypeParameterReach.Collect(type).Count > 0)];
    }

    private static List<IMistType> Instances(ProgramModelClass model, IReadOnlyList<IMistType> allocated, Dictionary<TypeParameter, int>? open,
        Func<IMistType, bool>? follows = null)
    {
        var bindings = Bindings(model, allocated, open, follows);
        var instances = new SortedDictionary<string, IMistType>(StringComparer.Ordinal);

        foreach(var instance in allocated.SelectMany(type => Instantiate(type, bindings.For(type), open is not null)))
        {
            _ = instances.TryAdd(TypeNameEmitter.Emit(instance) + Owners(instance, open), instance);
        }

        return [.. instances.Values];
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

    private static Bound Bindings(
        ProgramModelClass model, IReadOnlyList<IMistType> elementTypes, Dictionary<TypeParameter, int>? open, Func<IMistType, bool>? follows)
    {
        var edges = Edges(model).ToList();
        var sources = elementTypes.Concat(edges.Select(edge => edge.Argument)).ToList();
        edges.AddRange(Factored(model, sources.Where(follows ?? StampRepresentation.KeepsFactory)));
        var defaulted = follows is null
            ? Factored(model, sources.Where(DeclaresDefault)).Where(edge => !IsConfined(edge.Parameter, edge.Argument)).ToList()
            : [];
        var stamped = new Dictionary<TypeParameter, Dictionary<string, IMistType>>(ReferenceEqualityComparer.Instance);
        var bindings = defaulted.Count == 0 ? stamped : new Dictionary<TypeParameter, Dictionary<string, IMistType>>(ReferenceEqualityComparer.Instance);
        var bound = new Bound(stamped, bindings);
        var followed = edges.Select(edge => (edge.Parameter, edge.Argument, Within: bound.For(edge.Argument), Depth: int.MaxValue))
            .Concat(defaulted.Select(edge => (edge.Parameter, edge.Argument, Within: bindings, Depth: Nesting)))
            .ToList();

        for(var round = 0; round < Rounds; round++)
        {
            var grew = false;

            foreach(var (parameter, argument, within, depth) in followed)
            {
                foreach(var instance in Instantiate(argument, within, open is not null).Where(instance => NestsWithin(instance, depth)).ToList())
                {
                    var name = (parameter.IsDependent ? instance.FullyQualifiedName : TypeNameEmitter.Emit(instance)) + Owners(instance, open);
                    grew |= Bind(bindings, parameter, name, instance);

                    if(depth == int.MaxValue && !ReferenceEquals(stamped, bindings))
                    {
                        grew |= Bind(stamped, parameter, name, instance);
                    }
                }
            }

            if(!grew)
            {
                break;
            }
        }

        return bound;
    }

    private static bool Bind(Dictionary<TypeParameter, Dictionary<string, IMistType>> bindings, TypeParameter parameter, string name, IMistType instance)
    {
        if(!bindings.TryGetValue(parameter, out var bound))
        {
            bound = new Dictionary<string, IMistType>(StringComparer.Ordinal);
            bindings[parameter] = bound;
        }

        return bound.Count < Limit && bound.TryAdd(name, instance);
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

        var closings = SlotSensitivity.Closings(model, [.. SourceBodies.Of(model).Select(root => root.Root)])
            .SelectMany(closing => closing.Definition.TypeParametersList.Zip(closing.Arguments))
            .Concat(SlotRoutes.Answers(model, slot => slot.TypeParametersList.Count > 0)
                .SelectMany(answer => answer.Answer.TypeParametersList.Zip(answer.Slot.TypeParametersList.Cast<IMistType>())))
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

    private static bool DeclaresDefault(IMistType type)
    {
        return type is not (ClassType or AbstractType or ConstructedType { Definition: ClassType or AbstractType }) && !DeclaredZero.Holds(type);
    }

    private static bool IsConfined(TypeParameter parameter, IMistType argument)
    {
        return TypeParameterOccurrences.BearsCapture(argument) && (parameter.IsDependent || SlotSensitivity.RoutedClosings(argument).Count > 0);
    }

    private static bool NestsWithin(IMistType type, int depth)
    {
        return depth == int.MaxValue || (depth > 0 && CarrierVisibility.Parts(type).All(part => NestsWithin(part, depth - 1)));
    }

    private static bool IsStamped(TypeParameter parameter)
    {
        return parameter is { IsPack: false, IsDependent: false }
            && parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Stampable);
    }

    private static IEnumerable<(TypeParameter, IMistType)> Answers(ProgramModelClass model)
    {
        var types = SourceTypes.Of(model).ToList();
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
        IMistType type, Dictionary<TypeParameter, Dictionary<string, IMistType>> bindings, bool keepsOpen)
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

        return substitutions.Take(Limit).Select(substitution => substitution.Apply(type, interner: null));
    }

    private sealed record Bound(
        Dictionary<TypeParameter, Dictionary<string, IMistType>> Stamped, Dictionary<TypeParameter, Dictionary<string, IMistType>> Defaulted)
    {
        public Dictionary<TypeParameter, Dictionary<string, IMistType>> For(IMistType type)
        {
            return !ReferenceEquals(Stamped, Defaulted) && DeclaresDefault(type) ? Defaulted : Stamped;
        }
    }
}