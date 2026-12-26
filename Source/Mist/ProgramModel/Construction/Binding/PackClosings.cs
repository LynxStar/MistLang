using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The concrete closings the program gives a declaration's type parameters, followed through every generic
/// declaration that forwards its own. A declaration is known by its first type parameter. The closings are complete:
/// a type that a cycle of declarations would nest or widen without end is closed as <see cref="Unknown"/> instead.
/// </summary>
internal sealed class PackClosings
{
    /// <summary>
    /// Stands for a type no finite list holds and, spread at the end of a pack, for elements nothing can count.
    /// </summary>
    public static readonly TypeParameter Unknown = new("unknown", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };

    private readonly Dictionary<TypeParameter, IReadOnlyList<TypeParameter>> blocks = [];

    private readonly Dictionary<TypeParameter, List<TypeSubstitution>> paired = [];

    private readonly Dictionary<TypeParameter, Rows> known = [];

    private readonly Dictionary<TypeParameter, HashSet<TypeParameter>> forwards = [];

    private readonly Dictionary<TypeParameter, HashSet<TypeParameter>> reached = [];

    private sealed record Use(IReadOnlyList<TypeParameter> Parameters, IReadOnlyList<IMistType> Arguments)
    {
        public List<(IReadOnlyList<TypeParameter> Declaration, List<TypeParameter> Named)> Sources { get; init; } = [];

        public List<TuplePositionType> Positions { get; init; } = [];
    }

    private sealed class Rows
    {
        private readonly Dictionary<string, List<IReadOnlyList<IMistType>>> named = [];

        public List<IReadOnlyList<IMistType>> All { get; } = [];

        public bool Add(IReadOnlyList<IMistType> row)
        {
            var name = string.Join(' ', row.Select(type => type.Name));
            if(!named.TryGetValue(name, out var alike))
            {
                named[name] = alike = [];
            }

            if(alike.Exists(other => other.Zip(row).All(pair => TypeIdentity.Same(pair.First, pair.Second))))
            {
                return false;
            }

            alike.Add(row);
            All.Add(row);
            return true;
        }
    }

    public PackClosings(Model.ProgramModel model, IEnumerable<IReadOnlyList<TypeParameter>> declarations, bool answersSlots)
    {
        foreach(var block in model.Namespaces.Values.SelectMany(ns => ns.RegisteredExtensions).Where(block => block.TypeParametersList.Count > 0))
        {
            blocks[block.TypeParametersList[0]] = block.TypeParametersList;
        }

        var written = Uses(model, answersSlots).Where(use => use.Parameters.Count > 0).ToLookup(use => use.Parameters[0]);
        var uses = new List<Use>();
        var pending = new Queue<TypeParameter>(declarations.Select(declaration => declaration[0]));
        while(pending.TryDequeue(out var head))
        {
            if(!known.TryAdd(head, new Rows()))
            {
                continue;
            }

            foreach(var use in written[head].Select(use => Sourced(use.Parameters, use.Arguments)).OfType<Use>())
            {
                uses.Add(use);
                use.Sources.ForEach(source => pending.Enqueue(source.Declaration[0]));
            }
        }

        foreach(var (into, from) in uses.SelectMany(use => use.Parameters.Zip(use.Arguments)).SelectMany(pair => Flows(pair.Second), (pair, flow) => (pair.First, flow.From)))
        {
            if(!forwards.TryGetValue(from, out var targets))
            {
                forwards[from] = targets = [];
            }

            _ = targets.Add(into);
        }

        uses = uses.ConvertAll(use => use with { Arguments = [.. use.Arguments.Select((argument, index) => Widened(argument, use.Parameters[index]))] });
        bool grew;
        do
        {
            grew = false;
            foreach(var use in uses)
            {
                grew |= Grow(use);
            }
        }
        while(grew);

        foreach(var head in known.Keys)
        {
            if(head.DeclaringMethod is { } method && method.TypeParametersList.Exists(TupleReadBinding.Open)
                && method.DeclaringType is IHasTypeParameters owner && owner.TypeParametersList.Exists(TupleReadBinding.Open))
            {
                Pair(model.GenericCalls, method, owner, written[head].Count());
            }
        }
    }

    private void Pair(GenericCallRegistry calls, Method method, IHasTypeParameters owner, int uses)
    {
        var recorded = calls.OnReceivers(method);
        if(recorded.Count == 0 || recorded.Count != uses)
        {
            return;
        }

        List<TypeParameter> parameters = [.. method.TypeParametersList, .. owner.TypeParametersList];
        var pairs = new Rows();
        foreach(var (receiver, arguments) in recorded)
        {
            if(receiver is null || !ReferenceEquals(receiver.Definition, owner)
                || Sourced(parameters, [.. arguments, .. receiver.TypeArguments]) is not { } use
                || use.Sources.Exists(source => !known.TryGetValue(source.Declaration[0], out var rows) || rows.All.Count == 0))
            {
                return;
            }

            foreach(var closing in Closings(use.Sources))
            {
                if(Close(use, closing) is not { } row || row.Any(type => TypeParameterOccurrences.Mentions(type, Unknown)))
                {
                    return;
                }

                _ = pairs.Add(row);
            }
        }

        paired[method.TypeParametersList[0]] = pairs.All.ConvertAll(row => TypeSubstitution.ForParameters(parameters, row));
    }

    public IEnumerable<TypeSubstitution> Of(IReadOnlyList<IReadOnlyList<TypeParameter>> declarations)
    {
        if(declarations is [var method, var owner] && paired.TryGetValue(method[0], out var pairs)
            && ReferenceEquals(method[0].DeclaringMethod?.DeclaringType, owner[0].DeclaringType))
        {
            return pairs;
        }

        return Closings(declarations.Where(declaration => known[declaration[0]].All.Count > 0)
            .Select(declaration => (declaration, declaration.Where(TupleReadBinding.Open).ToList())));
    }

    private IEnumerable<TypeSubstitution> Closings(IEnumerable<(IReadOnlyList<TypeParameter> Declaration, List<TypeParameter> Named)> sources)
    {
        IEnumerable<TypeSubstitution> closings = [TypeSubstitution.Empty];
        foreach(var (declaration, named) in sources)
        {
            var indices = named.ConvertAll(parameter => declaration.TakeWhile(other => !ReferenceEquals(other, parameter)).Count());
            var rows = new Rows();
            foreach(var row in known[declaration[0]].All)
            {
                _ = rows.Add(indices.ConvertAll(index => row[index]));
            }

            closings = closings.SelectMany(closing => rows.All.Select(row => closing.Extend(TypeSubstitution.ForParameters(named, row))));
        }

        return closings;
    }

    private Use? Sourced(IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments)
    {
        var use = new Use(parameters, arguments) { Positions = [.. arguments.SelectMany(TypeParameterOccurrences.In).OfType<TuplePositionType>()] };
        foreach(var parameter in arguments.SelectMany(Named).Distinct())
        {
            if(DeclarationOf(parameter) is not { } declaration || !declaration.Contains(parameter))
            {
                return null;
            }

            if(use.Sources.Find(source => ReferenceEquals(source.Declaration[0], declaration[0])).Named is { } named)
            {
                named.Add(parameter);
            }
            else
            {
                use.Sources.Add((declaration, [parameter]));
            }
        }

        return use;
    }

    private bool Grow(Use use)
    {
        var grew = false;
        foreach(var closed in Closings(use.Sources).Select(closing => Close(use, closing)).OfType<IReadOnlyList<IMistType>>().ToList())
        {
            grew |= known[use.Parameters[0]].Add(closed);
        }

        return grew;
    }

    private static IReadOnlyList<IMistType>? Close(Use use, TypeSubstitution closing)
    {
        var elements = use.Positions.ConvertAll(position => TupleReadBinding.Element(closing, position) switch
        {
            TuplePositionType => Unknown,
            { } element when TypeParameterOccurrences.In(element).Any(parameter => parameter is TuplePositionType) => Unknown,
            { } element => closing.Apply(element, interner: null),
            null => null,
        });
        if(elements.Contains(null))
        {
            return null;
        }

        closing = closing.Extend(TypeSubstitution.ForParameters(use.Positions, elements));
        var arguments = use.Arguments.Select(argument => Counted(closing.Apply(argument, interner: null))).ToList();
        return arguments.SelectMany(TypeParameterOccurrences.In).All(parameter => ReferenceEquals(parameter, Unknown)) ? arguments : null;
    }

    private static IMistType Counted(IMistType argument)
    {
        return argument is LiftedType { Value: TypePackValue { Elements: var elements } } lifted
            && elements.TakeWhile(element => element is not SpreadType).Count() + 1 is var counted && counted < elements.Length
                ? new LiftedType(lifted.Type, new TypePackValue([.. elements.Take(counted)]))
                : argument;
    }

    private IMistType Widened(IMistType argument, TypeParameter into)
    {
        if(!Flows(argument).Any(flow => flow.Grows && Reaches(into, flow.From)))
        {
            return argument;
        }

        return argument is LiftedType { Value: TypePackValue pack } lifted
            ? new LiftedType(lifted.Type, new TypePackValue([.. pack.Elements.Select(widened)]))
            : Unknown;

        IMistType widened(IMistType element)
        {
            return element is not SpreadType spread ? Widened(element, into)
                : Flows(spread.Operand).Any(flow => Reaches(into, flow.From)) ? new SpreadType(Unknown)
                : element;
        }
    }

    private bool Reaches(TypeParameter from, TypeParameter to)
    {
        if(!reached.TryGetValue(from, out var found))
        {
            reached[from] = found = [from];
            var pending = new Queue<TypeParameter>(found);
            while(pending.TryDequeue(out var next))
            {
                foreach(var target in forwards.GetValueOrDefault(next, []).Where(found.Add))
                {
                    pending.Enqueue(target);
                }
            }
        }

        return found.Contains(to);
    }

    /// <summary>
    /// The parameters an argument passes on, and whether it wraps them in a larger type or a longer pack. Only that can
    /// close a cycle of declarations over types without end.
    /// </summary>
    private IEnumerable<(TypeParameter From, bool Grows)> Flows(IMistType argument)
    {
        return argument switch
        {
            TuplePositionType position => position.Shape.ElementTypes.SelectMany(element => Flows((element as SpreadType)?.Operand ?? element)),
            TypeParameter => Named(argument).Select(parameter => (parameter, false)),
            LiftedType { Value: TypePackValue { Elements: var elements } } => elements.SelectMany(element => element is SpreadType spread
                ? Flows(spread.Operand).Select(flow => (flow.From, flow.Grows || elements.Length > 1))
                : Flows(element)),
            _ => Named(argument).Select(parameter => (parameter, true)),
        };
    }

    private IEnumerable<TypeParameter> Named(IMistType type)
    {
        return TypeParameterOccurrences.In(type).SelectMany(parameter => parameter switch
        {
            TuplePositionType position => position.Shape.ElementTypes.SelectMany(Named),
            SettledParameter settled => Named(settled.Written),
            { EnclosingParameter: { } conditioned } when DeclarationOf(parameter)?.Contains(parameter) != true => [conditioned],
            _ => [parameter],
        });
    }

    private IReadOnlyList<TypeParameter>? DeclarationOf(TypeParameter parameter)
    {
        return parameter.DeclaringMethod?.TypeParametersList
            ?? (parameter.DeclaringType as IHasTypeParameters)?.TypeParametersList
            ?? blocks.Values.FirstOrDefault(block => block.Contains(parameter));
    }

    private static IEnumerable<(IReadOnlyList<TypeParameter> Parameters, IReadOnlyList<IMistType> Arguments)> Uses(Model.ProgramModel model, bool answersSlots)
    {
        foreach(var constructed in model.TypeInterner.ConstructedTypes)
        {
            for(var type = constructed; type is not null; type = type.Enclosing)
            {
                if(type.Definition is IHasTypeParameters generic)
                {
                    yield return (generic.TypeParametersList, type.TypeArguments);
                }
            }
        }

        foreach(var (method, arguments) in model.GenericCalls.All())
        {
            yield return (method.TypeParametersList, arguments);
        }

        var blockCalls = model.GenericCalls.OfBlocks().Concat(model.GenericCalls.All().Select(call => call.Method))
            .Select(method => (Block: method.DeclaringBlock, Closing: (TypeSubstitution?)method.BlockClosing))
            .Concat(model.GenericCalls.Reads().Select(read => (read.Block, read.BlockClosing)));
        foreach(var (block, closing) in blockCalls)
        {
            if(block is { TypeParametersList: { Count: > 0 } parameters } && closing is not null)
            {
                yield return (parameters, [.. parameters.Select(parameter => closing.Apply(parameter, interner: null))]);
            }
        }

        if(answersSlots)
        {
            foreach(var (_, slot, answer, _) in model.TypesByFQN.Values.OfType<ConcreteType>().Where(type => type.Assembly.HasMistSource)
                .SelectMany(type => ContextCalls.Answers(type, model.TypeInterner)).Where(answer => answer.Slot.TypeParametersList.Exists(TupleReadBinding.Open)).ToList())
            {
                yield return (answer.Member.TypeParametersList, slot.TypeParametersList);
            }
        }
    }
}