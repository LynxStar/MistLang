using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The closings a program gives each struct that declares a default, where a type parameter names what closes it. The
/// arguments of one closing are followed together, so <c>Top</c> of both parameters of a <c>Bank</c> is closed once per
/// <c>Bank</c> and not once per pairing of what either parameter is ever bound to. Every closing the source writes closed
/// is followed. The ones reached from it are followed shallowest first up to <see cref="Limit"/> for each declaration,
/// because a generic that nests itself has no finite list of them, and to <see cref="Nesting"/> levels, or as deep as the
/// source writes one, because a type's name can double with each level. A type closed by two declarations takes the
/// shallowest closings of both, up to <see cref="Paired"/> pairs, less those that break a constraint relating the two,
/// which the program never forms and C# refuses to name. A captured value a C# name would spell is not
/// followed, since only the capturing body can name it.
/// </summary>
internal sealed class DefaultClosings
{
    private const int Limit = 256;

    private const int Paired = 16 * Limit;

    private const int Nesting = 6;

    private readonly Dictionary<TypeParameter, TypeParameter> owners = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TypeParameter, List<TypeSubstitution>> known = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TypeParameter, int> reached = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<(TypeParameter Owner, string Name)> seen = [];
    private readonly PriorityQueue<Closing, (int Depth, int Order)> pending = new();
    private readonly List<Relation> relations;
    private readonly TypeInterner interner = new();
    private readonly CloneDerivation clones;
    private int nesting = Nesting;

    private DefaultClosings(IEnumerable<TypeParameter> parameters, ILookup<TypeParameter, Fill> fills, CloneDerivation clones)
    {
        this.clones = clones;
        var open = Open(parameters, fills).ToLookup(entry => entry.Source, entry => entry.Fill, (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        relations = [.. owners.Keys.SelectMany(Relations)];

        while(pending.TryDequeue(out var closing, out _))
        {
            var count = reached.GetValueOrDefault(closing.Owner);
            if(!closing.IsWritten && count >= Limit)
            {
                continue;
            }

            reached[closing.Owner] = closing.IsWritten ? count : count + 1;
            Known(closing.Owner).Add(closing.Arguments);

            foreach(var fill in open[closing.Owner])
            {
                foreach(var substitution in Substitutions(fill.Arguments, closing).Take(Limit))
                {
                    Follow(fill, substitution);
                }
            }
        }
    }

    public static IEnumerable<IMistType> Of(IReadOnlyList<IMistType> allocated, IEnumerable<IMistType> stored,
        Func<IEnumerable<(IReadOnlyList<TypeParameter> Parameters, IReadOnlyList<IMistType> Arguments)>> fills, CloneDerivation clones)
    {
        if(!allocated.Concat(stored).Any(IsFollowed))
        {
            return [];
        }

        var open = allocated.Where(DeclaresDefault).Select(type => (Type: type, Parameters: Parameters(type))).Where(entry => entry.Parameters.Count > 0).ToList();
        var byParameter = fills().Where(fill => fill.Parameters.Count > 0 && fill.Arguments.Count == fill.Parameters.Count
                && !fill.Parameters.Zip(fill.Arguments).Any(pair => IsConfined(pair.First, pair.Second)))
            .SelectMany(fill => fill.Parameters.Select(parameter => (Parameter: parameter, Fill: new Fill(fill.Parameters, fill.Arguments))))
            .ToLookup(entry => entry.Parameter, entry => entry.Fill, (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        var closings = new DefaultClosings(open.SelectMany(entry => entry.Parameters), byParameter, clones);

        return open.SelectMany(entry => closings.Substitutions([entry.Type], fixedAt: null).Select(substitution => substitution.Apply(entry.Type, interner: null)));
    }

    private static bool IsFollowed(IMistType type)
    {
        return Parameters(type) is { Count: > 0 } parameters
            && (parameters.Any(parameter => !StampInstantiations.IsStamped(parameter)) || parameters.Count > 1)
            && DeclaresDefault(type);
    }

    private static bool DeclaresDefault(IMistType type)
    {
        return type is not (ClassType or AbstractType or ConstructedType { Definition: ClassType or AbstractType }) && !DeclaredZero.Holds(type);
    }

    private static bool IsConfined(TypeParameter parameter, IMistType argument)
    {
        return TypeParameterOccurrences.BearsCapture(argument) && (parameter.IsDependent || SlotSensitivity.RoutedClosings(argument).Count > 0);
    }

    private List<(TypeParameter Source, Fill Fill)> Open(IEnumerable<TypeParameter> parameters, ILookup<TypeParameter, Fill> fills)
    {
        var found = new List<(TypeParameter, Fill)>();
        var unfollowed = new Stack<TypeParameter>(parameters);

        while(unfollowed.TryPop(out var parameter))
        {
            if(owners.ContainsKey(parameter) || !fills[parameter].Any())
            {
                continue;
            }

            foreach(var declared in fills[parameter].First().Parameters)
            {
                owners[declared] = fills[parameter].First().Owner;
            }

            foreach(var fill in fills[parameter])
            {
                var sources = fill.Arguments.SelectMany(Parameters).Distinct().ToList();

                if(sources.Count == 0)
                {
                    nesting = Math.Max(nesting, fill.Arguments.Max(Depth));
                    Enqueue(fill, fill.Arguments, isWritten: true);
                    continue;
                }

                found.AddRange(sources.Select(source => (source, fill)));
                sources.ForEach(unfollowed.Push);
            }
        }

        return [.. found.Where(entry => owners.ContainsKey(entry.Item1)).Select(entry => (Source: owners[entry.Item1], Fill: entry.Item2)).Distinct()];
    }

    private void Follow(Fill fill, TypeSubstitution substitution)
    {
        var arguments = fill.Arguments.Select(argument => substitution.Apply(argument, interner: null)).ToList();

        if(arguments.TrueForAll(argument => Depth(argument) <= nesting))
        {
            Enqueue(fill, arguments, isWritten: false);
        }
    }

    private void Enqueue(Fill fill, IReadOnlyList<IMistType> arguments, bool isWritten)
    {
        var closed = fill.Parameters.Zip(arguments).ToList();
        var name = string.Join("|", closed.Select(pair => pair.First.IsDependent ? pair.Second.FullyQualifiedName : TypeNameEmitter.Emit(pair.Second)));

        if(seen.Add((fill.Owner, name)))
        {
            var substitution = closed.Aggregate(TypeSubstitution.Empty, (all, pair) => all.With(pair.First, pair.Second));
            pending.Enqueue(new Closing(fill.Owner, substitution, isWritten), (arguments.Max(Depth), seen.Count));
        }
    }

    private IEnumerable<TypeSubstitution> Substitutions(IEnumerable<IMistType> types, Closing? fixedAt)
    {
        var declarations = types.SelectMany(Parameters).Select(parameter => owners.GetValueOrDefault(parameter)).Distinct().ToList();

        if(declarations.Contains(null))
        {
            return [];
        }

        var width = Width(declarations);

        var pairs = declarations.Aggregate((IEnumerable<TypeSubstitution>)[TypeSubstitution.Empty], (all, owner) => ReferenceEquals(owner, fixedAt?.Owner)
            ? all.Select(substitution => substitution.Extend(fixedAt!.Arguments))
            : all.SelectMany(substitution => Known(owner!).Take(width).Select(substitution.Extend)));
        var related = relations.FindAll(relation => relation.Declarations.TrueForAll(declarations.Contains));

        return related.Count == 0 ? pairs : pairs.Where(substitution => related.TrueForAll(relation => Holds(relation, substitution)));
    }

    private IEnumerable<Relation> Relations(TypeParameter parameter)
    {
        foreach(var constraint in parameter.ConstraintsList)
        {
            var named = constraint switch
            {
                TypeConstraint typed => Parameters(typed.ConstraintType),
                ConstructorConstraint constructor => [.. constructor.ParameterTypes.SelectMany(Parameters)],
                _ => [],
            };
            var declarations = named.Append(parameter).Select(each => owners.GetValueOrDefault(each)).Distinct().ToList();

            if(declarations.Count > 1 && !declarations.Contains(null))
            {
                yield return new Relation(parameter, constraint, declarations);
            }
        }
    }

    private bool Holds(Relation relation, TypeSubstitution substitution)
    {
        var closing = new TypeArgumentClosing(relation.Parameter, substitution.Apply(relation.Parameter, interner), null!, substitution);
        return ConstraintAnalyzer.Admits(closing, interner, clones, constraint => ReferenceEquals(constraint, relation.Constraint));
    }

    private int Width(List<TypeParameter?> declarations)
    {
        var width = declarations.Count == 0 ? 0 : declarations.Max(owner => Known(owner!).Count);

        while(declarations.Count > 1 && declarations.Aggregate(1L, (pairs, owner) => pairs * Math.Min(Known(owner!).Count, width)) > Paired)
        {
            width /= 2;
        }

        return width;
    }

    private List<TypeSubstitution> Known(TypeParameter owner)
    {
        if(!known.TryGetValue(owner, out var closings))
        {
            closings = [];
            known[owner] = closings;
        }

        return closings;
    }

    private static List<TypeParameter> Parameters(IMistType type)
    {
        return [.. TypeParameterReach.Collect(type).Union(TypeParameterReach.Spelled(type))];
    }

    private static int Depth(IMistType type)
    {
        IEnumerable<IMistType> enclosing = type is ConstructedType { Enclosing: { } around } ? [around] : [];
        return 1 + CarrierVisibility.Parts(type).Concat(enclosing).Select(Depth).DefaultIfEmpty().Max();
    }

    private sealed record Relation(TypeParameter Parameter, TypeParameterConstraint Constraint, List<TypeParameter?> Declarations);

    private sealed record Closing(TypeParameter Owner, TypeSubstitution Arguments, bool IsWritten);

    private sealed record Fill(IReadOnlyList<TypeParameter> Parameters, IReadOnlyList<IMistType> Arguments)
    {
        public TypeParameter Owner => Parameters[0];
    }
}