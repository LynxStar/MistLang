using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The closings a program gives each struct that declares a default, where a type parameter names what closes it. The
/// arguments of one closing are followed together with those of the declarations around it
/// (<see cref="ClosingFills"/>), so <c>Top</c> of a <c>Bank</c>'s parameter and its method's is closed once per call
/// and not once per pairing of what either is ever bound to. Every closing the source writes closed is followed. A
/// generic that nests itself has no finite list of closings, so the ones reached by nesting are followed shallowest
/// first up to <see cref="Limit"/> for each declaration, and to <see cref="Nesting"/> levels, or as deep as the source
/// writes one. Where no generic nests itself the list is finite and is followed however deep it goes. Only its size is
/// held: to <see cref="Paired"/> pairs and as many nestings before those limits apply, and past <see cref="Nesting"/>
/// levels to <see cref="Spelled"/> parts in all, because a type's name can double with each level. The model also holds
/// types that analysis derived from these, and following the written ones reaches those again, which then counts as
/// reached from them, so only the <see cref="Derived"/> shallowest open ones are read. A type no single declaration
/// closes takes the shallowest closings of each, up to <see cref="Paired"/> pairs. The program may never form such a
/// pair, so one that breaks a constraint between its arguments is dropped: C# refuses to name it. A captured value a C#
/// name would spell is not followed, since only the capturing body can name it.
/// </summary>
internal sealed class DefaultClosings
{
    private const int Limit = 256;

    private const int Paired = 16 * Limit;

    private const int Nesting = 6;

    private const int Spelled = 64 * Paired;

    private const int Derived = 16;

    private readonly Dictionary<TypeParameter, TypeParameter> owners = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TypeParameter, List<TypeSubstitution>> known = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TypeParameter, int> reached = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(TypeParameter Owner, string Name), bool> bounded = [];
    private readonly HashSet<(TypeParameter Owner, string Name)> followed = [];
    private readonly PriorityQueue<Closing, (int Depth, int Order)> pending = new();
    private readonly Dictionary<TypeParameter, HashSet<TypeParameter>> scopes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ConstructedType, bool> admitted = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TypeParameter, int[]> shallower = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IMistType, int> depths = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IMistType, int> sizes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(IMistType, TypeSubstitution), string?> read = [];
    private readonly Dictionary<(IMistType, bool, bool), string> names = [];
    private readonly TypeInterner interner = new();
    private readonly CloneDerivation clones;
    private readonly CopiedArguments copied;
    private int nesting = Nesting;
    private int paired;
    private int nested;
    private int spelled;
    private int queued;
    private bool isCut;

    private DefaultClosings(IEnumerable<TypeParameter> parameters, ILookup<TypeParameter, ClosingFill> fills, CloneDerivation clones)
    {
        this.clones = clones;
        copied = new CopiedArguments(fills.SelectMany(fill => fill));
        var open = Open(parameters, fills).ToLookup(entry => entry.Source, entry => (entry.Fill, entry.Declarations), (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        var recursive = Recursive(open);

        while(pending.TryDequeue(out var closing, out _))
        {
            var count = reached.GetValueOrDefault(closing.Owner);
            if(!closing.IsBounded && (bounded[(closing.Owner, closing.Name)] || count >= Limit))
            {
                isCut |= !bounded[(closing.Owner, closing.Name)];
                continue;
            }

            reached[closing.Owner] = closing.IsBounded ? count : count + 1;

            if(followed.Add((closing.Owner, closing.Name)))
            {
                Known(closing.Owner).Add(closing.Arguments);
            }

            foreach(var (fill, declarations) in open[closing.Owner])
            {
                foreach(var substitution in Substitutions(declarations, closing, fill.Ties))
                {
                    if(declarations.Count > 1 && ++paired > Paired)
                    {
                        isCut = true;
                        break;
                    }

                    var isBounded = closing.IsBounded || declarations.Count > 1;
                    Follow(fill, substitution, isBounded && (!fill.Nests || (!recursive.Contains(fill) && ++nested <= Paired)));
                }
            }
        }
    }

    public static IEnumerable<IMistType> Of(ProgramModelClass model, IReadOnlyList<IMistType> allocated, IEnumerable<IMistType> stored)
    {
        if(!allocated.Concat(stored).Any(IsFollowed))
        {
            return [];
        }

        var open = allocated.Where(DeclaresDefault).Select(type => (Type: type, Parameters: Parameters(type))).Where(entry => entry.Parameters.Count > 0).ToList();
        var fills = ClosingFills.Of(model).Where(fill => !fill.Arguments.Any(AnonymousTypeArguments.HasNoName) && Confined(fill).All(IsCopied)).ToList();
        var unconfined = fills.FindAll(fill => !Confined(fill).Any());
        var closed = Close(model, open, unconfined);

        // Followed apart, so that these take no room from the closings above, and kept only where no value is lost.
        return fills.Count == unconfined.Count ? closed
            : closed.Concat(Close(model, open, fills).Where(type => TypeParameterOccurrences.BearsCapture(type) && !StorageStamping.ReadsCapture(type)));
    }

    private static IEnumerable<IMistType> Close(ProgramModelClass model, List<(IMistType Type, List<TypeParameter> Parameters)> open, IEnumerable<ClosingFill> fills)
    {
        var byParameter = fills.SelectMany(fill => fill.Own.Select(parameter => (Parameter: parameter, Fill: fill)))
            .ToLookup(entry => entry.Parameter, entry => entry.Fill, (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        var closings = new DefaultClosings(open.SelectMany(entry => entry.Parameters), byParameter, model.Clones);

        var written = ClosingFills.Written(model);
        var derived = open.Where(entry => entry.Type is ConstructedType && !written.Contains(entry.Type.FullyQualifiedName)).Select(entry => entry.Type).ToHashSet();

        return open.Select(entry => entry.Type).Where(type => !derived.Contains(type))
            .Concat(derived.OrderBy(closings.Depth).Take(Derived))
            .SelectMany(type => closings.Substitutions(closings.Declarations([type]), fixedAt: null, ties: [])
                .Select(substitution => substitution.Apply(type, closings.interner))
                .Where(closed => !derived.Contains(type) || closings.Depth(closed) <= closings.nesting))
            .Distinct()
            .Where(closings.IsAdmitted);
    }

    /// <returns>Null when a limit left some closing out, so that the list tells nothing about a type missing from it.</returns>
    public static IReadOnlyList<IMistType>? Joined(ProgramModelClass model, MemberType definition)
    {
        var parameters = definition.TypeParametersList.Union(TypeParameterReach.Around(definition.DeclaringType)).ToList();
        var fills = ClosingFills.Of(model).Where(fill => !fill.Arguments.Any(AnonymousTypeArguments.HasNoName))
            .SelectMany(fill => fill.Own.Select(parameter => (Parameter: parameter, Fill: fill)))
            .ToLookup(entry => entry.Parameter, entry => entry.Fill, (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        var closings = new DefaultClosings(parameters, fills, model.Clones);
        var open = closings.interner.GetOrCreateConstructedType(definition, definition.TypeParametersList, Around(definition.DeclaringType, closings.interner));
        var joined = closings.Substitutions(closings.Declarations([open]), fixedAt: null, ties: []).Select(substitution => substitution.Apply(open, closings.interner)).ToList();
        return closings.isCut ? null : joined;
    }

    private static ConstructedType? Around(MistType? declaring, TypeInterner interner)
    {
        return declaring is not MemberType { } owner ? null
            : TypeParameterReach.Around(owner).Count == 0 ? null
            : interner.GetOrCreateConstructedType(owner, owner.TypeParametersList, Around(owner.DeclaringType, interner));
    }

    public static Func<IMistType, bool> Admission(ProgramModelClass model)
    {
        return new DefaultClosings([], Array.Empty<ClosingFill>().ToLookup(fill => fill.Owner), model.Clones).IsAdmitted;
    }

    private static bool IsFollowed(IMistType type)
    {
        return Parameters(type) is { Count: > 0 } parameters
            && (parameters.Any(parameter => !StampInstantiations.IsStamped(parameter)) || parameters.Count > 1 || EnclosingWitnesses.Stored(type).Any())
            && DeclaresDefault(type);
    }

    private static bool DeclaresDefault(IMistType type)
    {
        return type is not (ClassType or AbstractType or ConstructedType { Definition: ClassType or AbstractType }) && !DeclaredZero.Holds(type);
    }

    private static IEnumerable<TypeParameter> Confined(ClosingFill fill)
    {
        return fill.Parameters.Zip(fill.Arguments).Where(pair => TypeParameterOccurrences.BearsCapture(pair.Second)
            && (pair.First.IsDependent || SlotSensitivity.RoutedClosings(pair.Second).Count > 0)).Select(pair => pair.First);
    }

    private static bool IsCopied(TypeParameter parameter)
    {
        return !parameter.IsDependent && (parameter.DeclaringMethod is { } method ? UnionSpecialization.Specializes(method) : parameter.DeclaringType is { } owner && UnionSpecialization.Specializes(owner));
    }

    private List<(TypeParameter Source, ClosingFill Fill, List<TypeParameter> Declarations)> Open(IEnumerable<TypeParameter> parameters, ILookup<TypeParameter, ClosingFill> fills)
    {
        var found = new List<ClosingFill>();
        var closed = new List<ClosingFill>();
        var unfollowed = new Stack<TypeParameter>(parameters);

        while(unfollowed.TryPop(out var parameter))
        {
            if(owners.ContainsKey(parameter) || !fills[parameter].Any())
            {
                continue;
            }

            foreach(var declared in fills[parameter].First().Own)
            {
                owners[declared] = fills[parameter].First().Owner;
            }

            scopes[owners[parameter]] = fills[parameter].Select(fill => fill.Parameters.ToHashSet<TypeParameter>(ReferenceEqualityComparer.Instance))
                .Aggregate((common, scope) => [.. common.Where(scope.Contains)]);

            var derived = fills[parameter].Where(fill => !fill.IsWritten && fill.Sources.Any(source => Parameters(source).Count > 0))
                .OrderBy(fill => fill.Arguments.Max(Depth)).Skip(Derived).ToHashSet<ClosingFill>(ReferenceEqualityComparer.Instance);

            foreach(var fill in fills[parameter].Where(fill => !derived.Contains(fill)))
            {
                var sources = fill.Sources.SelectMany(Parameters).Distinct().ToList();

                if(sources.Count == 0)
                {
                    closed.Add(fill);
                    continue;
                }

                found.Add(fill);
                sources.ForEach(unfollowed.Push);
            }
        }

        nesting = closed.Where(fill => fill.IsWritten).SelectMany(fill => fill.Arguments).Select(Depth).Append(nesting).Max();

        foreach(var fill in closed.OrderByDescending(fill => fill.IsWritten).Where(fill => IsKept(fill.Owner, fill.Arguments, fill.IsWritten)))
        {
            Enqueue(fill, fill.Arguments, fill.IsWritten);
        }

        return [.. found.Select(fill => (Fill: fill, Declarations: Declarations(fill.Sources)))
            .SelectMany(entry => entry.Declarations.Select(owner => (Source: owner, entry.Fill, entry.Declarations)))];
    }

    private static HashSet<ClosingFill> Recursive(ILookup<TypeParameter, (ClosingFill Fill, List<TypeParameter> Declarations)> open)
    {
        var following = new Dictionary<TypeParameter, HashSet<TypeParameter>>(ReferenceEqualityComparer.Instance);

        return open.SelectMany(entries => entries).Where(entry => entry.Fill.Nests && entry.Declarations.Exists(follow(entry.Fill.Owner).Contains))
            .Select(entry => entry.Fill).ToHashSet<ClosingFill>(ReferenceEqualityComparer.Instance);

        HashSet<TypeParameter> follow(TypeParameter owner)
        {
            if(!following.TryGetValue(owner, out var found))
            {
                found = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
                following[owner] = found;
                var unfollowed = new Stack<TypeParameter>([owner]);

                while(unfollowed.TryPop(out var next))
                {
                    if(found.Add(next))
                    {
                        open[next].Select(entry => entry.Fill.Owner).ToList().ForEach(unfollowed.Push);
                    }
                }
            }

            return found;
        }
    }

    private void Follow(ClosingFill fill, TypeSubstitution substitution, bool isBounded)
    {
        var arguments = fill.Arguments.Select(argument => substitution.Apply(argument, interner)).ToList();

        if(IsKept(fill.Owner, arguments, isBounded) && arguments.TrueForAll(IsAdmitted)
            && Holds(fill.Own, TypeSubstitution.ForParameters(fill.Parameters, arguments)))
        {
            Enqueue(fill, arguments, isBounded);
        }
    }

    private bool IsKept(TypeParameter owner, IReadOnlyList<IMistType> arguments, bool isBounded)
    {
        var depth = arguments.Max(Depth);
        var isKept = depth > nesting
            ? isBounded && spelled + arguments.Sum(argument => (long)Size(argument)) <= Spelled
            : isBounded || !shallower.TryGetValue(owner, out var counts) || counts.Take(depth).Sum() < Limit;
        isCut |= !isKept;
        return isKept;
    }

    private void Enqueue(ClosingFill fill, IReadOnlyList<IMistType> arguments, bool isBounded)
    {
        var closed = fill.Parameters.Zip(arguments).ToList();
        var name = string.Join("|", closed.Select(pair => Name(pair.First, pair.Second)));

        if(!bounded.TryGetValue((fill.Owner, name), out var isSettled) || (isBounded && !isSettled))
        {
            bounded[(fill.Owner, name)] = isBounded;
            var substitution = closed.Aggregate(TypeSubstitution.Empty, (all, pair) => all.With(pair.First, pair.Second));
            var depth = arguments.Max(Depth);
            pending.Enqueue(new Closing(fill.Owner, name, substitution, isBounded), (depth, ++queued));

            if(!isBounded)
            {
                _ = shallower.TryAdd(fill.Owner, new int[nesting + 1]);
                shallower[fill.Owner][depth]++;
            }
            else if(depth > nesting)
            {
                spelled += arguments.Sum(Size);
            }
        }
    }

    private IEnumerable<TypeSubstitution> Substitutions(
        List<TypeParameter> declarations, Closing? fixedAt, IReadOnlyList<(TypeParameter Slot, IMistType Implemented)> ties)
    {
        if(declarations.Count == 0)
        {
            return [];
        }

        var width = fixedAt is null ? Width(declarations) : int.MaxValue;

        return declarations.Aggregate((IEnumerable<TypeSubstitution>)[TypeSubstitution.Empty], (all, owner) => ReferenceEquals(owner, fixedAt?.Owner)
            ? all.Select(substitution => substitution.Extend(fixedAt!.Arguments))
            : all.SelectMany(substitution => Known(owner).Take(width).Where(closing => ties.All(tie => Agrees(tie, substitution, closing))).Select(substitution.Extend)));
    }

    private bool Agrees((TypeParameter Slot, IMistType Implemented) tie, TypeSubstitution first, TypeSubstitution second)
    {
        return (Read(tie.Slot, first) ?? Read(tie.Slot, second)) is not { } slot
            || (Read(tie.Implemented, first) ?? Read(tie.Implemented, second)) is not { } implemented
            || slot == implemented;
    }

    private string? Read(IMistType type, TypeSubstitution closing)
    {
        if(!read.TryGetValue((type, closing), out var name))
        {
            name = Parameters(type).TrueForAll(closing.Bindings.ContainsKey) ? TypeNameEmitter.Emit(closing.Apply(type, interner)) : null;
            read[(type, closing)] = name;
        }

        return name;
    }

    private string Name(TypeParameter parameter, IMistType argument)
    {
        var isCopied = copied.Reach(parameter);

        if(!names.TryGetValue((argument, parameter.IsDependent, isCopied), out var name))
        {
            name = parameter.IsDependent ? argument.FullyQualifiedName : TypeNameEmitter.Emit(argument) + (isCopied ? $"|{argument.FullyQualifiedName}" : "");
            names[(argument, parameter.IsDependent, isCopied)] = name;
        }

        return name;
    }

    private List<TypeParameter> Declarations(IEnumerable<IMistType> types)
    {
        var named = types.SelectMany(Parameters).Distinct().ToList();

        if(!named.TrueForAll(owners.ContainsKey))
        {
            return [];
        }

        var declarations = named.Select(parameter => owners[parameter]).Distinct().ToList();
        return declarations.Find(owner => named.TrueForAll(scopes[owner].Contains)) is { } innermost ? [innermost] : declarations;
    }

    private bool IsAdmitted(IMistType type)
    {
        return SlotSensitivity.Constructed(type).All(constructed =>
        {
            if(!admitted.TryGetValue(constructed, out var holds))
            {
                holds = constructed.Definition is not IHasTypeParameters definition || Holds(definition.TypeParametersList, TypeSubstitution.ForReceiver(constructed));
                admitted[constructed] = holds;
            }

            return holds;
        });
    }

    private bool Holds(IReadOnlyList<TypeParameter> parameters, TypeSubstitution closing)
    {
        return parameters.Where(parameter => parameter.ConstraintsList.Exists(constraint => RelatesOthers(parameter, constraint)))
            .All(parameter => ConstraintAnalyzer.Admits(new TypeArgumentClosing(parameter, closing.Apply(parameter, interner), null!, closing),
                interner, clones, constraint => RelatesOthers(parameter, constraint)));
    }

    private static bool RelatesOthers(TypeParameter parameter, TypeParameterConstraint constraint)
    {
        return constraint switch
        {
            TypeConstraint typed => Parameters(typed.ConstraintType).Exists(named => !ReferenceEquals(named, parameter)),
            ConstructorConstraint constructor => constructor.ParameterTypes.SelectMany(Parameters).Any(named => !ReferenceEquals(named, parameter)),
            _ => false,
        };
    }

    private int Width(List<TypeParameter> declarations)
    {
        var width = declarations.Count == 0 ? 0 : declarations.Max(owner => Known(owner).Count);

        while(declarations.Count > 1 && declarations.Aggregate(1L, (pairs, owner) => pairs * Math.Min(Known(owner).Count, width)) > Paired)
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

    private int Depth(IMistType type)
    {
        if(!depths.TryGetValue(type, out var depth))
        {
            depth = 1 + Parts(type).Select(Depth).DefaultIfEmpty().Max();
            depths[type] = depth;
        }

        return depth;
    }

    private int Size(IMistType type)
    {
        if(!sizes.TryGetValue(type, out var size))
        {
            size = (int)Math.Min(1 + Parts(type).Sum(part => (long)Size(part)), Spelled + 1);
            sizes[type] = size;
        }

        return size;
    }

    private static IEnumerable<IMistType> Parts(IMistType type)
    {
        IEnumerable<IMistType> enclosing = type is ConstructedType { Enclosing: { } around } ? [around] : [];
        return CarrierVisibility.Parts(type).Concat(enclosing);
    }

    private sealed record Closing(TypeParameter Owner, string Name, TypeSubstitution Arguments, bool IsBounded);
}