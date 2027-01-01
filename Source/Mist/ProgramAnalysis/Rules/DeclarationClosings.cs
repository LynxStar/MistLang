using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class DeclarationClosings(CloneDerivation clones, ClosingDependencies dependencies, TypeInterner interner)
{
    private readonly MemberApplicability applicability = new(clones, dependencies);

    // A form a path leaves open keeps no condition that path met, so the backend must not find it among the program's types.
    private readonly TypeInterner forms = new();
    private readonly Dictionary<TypeSubstitution, bool> closes = new(ReferenceEqualityComparer.Instance);

    public IEnumerable<ClosedTypeUse> Reach(IEnumerable<ClosingUse> seeds, Action<MemberClosing>? closedCall = null)
    {
        var pending = new Queue<Visit>();
        var identities = new ClosingIdentity();
        var visited = new Dictionary<int, bool>();
        var arrayPaths = new Dictionary<ArrayPath, int>();
        var mayExposeArrayElement = new Dictionary<IMistType, bool>(ReferenceEqualityComparer.Instance);
        var rootLabels = new ClosingRootLabels();
        var expanded = new Dictionary<(object Definition, string Roots, bool ArrayElementOnly, string ArrayForms), bool>();
        var grown = new Dictionary<(object Definition, int Position, string Root, bool ArrayElementOnly), bool>();
        var expandedArrays = new HashSet<(object Definition, string Roots, string WrittenForms)>();
        IReadOnlySet<TypeParameter> seedParameters = new HashSet<TypeParameter>();

        // Exhaust each source seed before the next one so transitive uses inherit the earliest source site.
        foreach(var seed in seeds.Where(use => use.Node is not null)
            .OrderBy(use => DiagnosticHelper.ResolveLocation(use.Node!).Location.Path, StringComparer.Ordinal)
            .ThenBy(use => use.Node!.Span.Start))
        {
            seedParameters = dependencies.ParametersInScope(seed.BoundIn);
            arrayPaths.Clear();
            expanded.Clear();
            grown.Clear();
            expandedArrays.Clear();
            add(seed, TypeSubstitution.Empty, seed, parent: null);

            while(pending.TryDequeue(out var current))
            {
                if(current.Type is UnionType or ITupleType)
                {
                    yield return reached(current, current.Type);
                    continue;
                }

                var identity = current.Type is { } closed ? identities.Of(closed) : identities.Of(current.Scope!, current.Arguments);
                if(!current.ArrayElementOnly && visited.TryGetValue(identity, out var judgedStorage) && (judgedStorage || !current.HoldsStorage))
                {
                    if(current.Parent is null)
                    {
                        continue;
                    }

                    // A shared dependency can expose an array independently for each originating closing.
                    current = current with { ArrayElementOnly = true, HoldsStorage = false };
                }

                if(current.ArrayElementOnly && current.Type is ConstructedType array && OwnedTypeArguments.IsArray(array.Definition))
                {
                    if(current.Open is ConstructedType { TypeArguments: [var openElement, ..] }
                        && array.TypeArguments is [var element, ..] && !ReferenceEquals(element, openElement) && Settled(element, seedParameters))
                    {
                        yield return reached(current, array);
                    }

                    continue;
                }

                if(current is { Type: { } type, ArrayElementOnly: false })
                {
                    yield return reached(current, type);
                }

                if(!current.ExpandDependencies)
                {
                    continue;
                }

                // A written path matters when substitution can introduce a forbidden element discipline.
                var trackPath = current.Substitution.Bindings.Values.Any(canExposeArrayElement);
                var path = new ArrayPath(0, identity, null, null);
                if(trackPath)
                {
                    var written = current switch
                    {
                        { Open: { } open } => (int?)identities.Of(open),
                        { Scope: not null, Written: { } call } => identities.Of(call),
                        _ => null,
                    };
                    path = new ArrayPath(current.Parent?.ArrayPathId ?? 0, identity, current.DeclarationScope, written);
                }

                if(!arrayPaths.TryAdd(path, arrayPaths.Count + 1) && current.ArrayElementOnly)
                {
                    continue;
                }

                current = current with { ArrayPathId = arrayPaths[path] };
                if(!current.ArrayElementOnly)
                {
                    visited[identity] = current.HoldsStorage;
                }

                if(Recursive(current))
                {
                    var positions = PositionsOf(current);
                    var growing = Growing(current, positions, identities);
                    var fresh = growing
                        ? Claim(grown, positions.Select((argument, index) => (current.Definition, index, rootLabels.Root(argument), current.ArrayElementOnly)), current.HoldsStorage)
                        : Claim(expanded, [(current.Definition, rootsOf(positions), current.ArrayElementOnly,
                            current.ArrayElementOnly && trackPath
                                ? string.Join(";", writtenArgumentForms(current).Select(identities.OfArguments).Distinct().Order())
                                : "")], current.HoldsStorage);
                    // Written roots distinguish a new array exposure without retaining every depth of a growing type.
                    var freshArray = trackPath && expandedArrays.Add((current.Definition, arrayRootsOf(positions),
                        string.Join("|", writtenArgumentForms(current).Select(arrayRootsOf).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))));
                    if(!fresh)
                    {
                        if(current.Scope is { } scope && (!freshArray || !current.ArrayElementOnly))
                        {
                            foreach(var localType in dependencies.OfCallable(scope).OfType<TypeUse>())
                            {
                                add(localType, current.Substitution, current.Seed, current, expandDependencies: false);
                            }
                        }

                        if(!freshArray)
                        {
                            continue;
                        }

                        current = current with { ArrayElementOnly = true, HoldsStorage = false };
                    }
                }

                var uses = current.Type is ConstructedType construction
                    ? dependencies.Of(construction.Definition)
                    : dependencies.OfCallable(current.Scope);
                foreach(var dependency in uses.Where(applicability.At(current.Substitution)))
                {
                    add(dependency, current.Substitution, current.Seed, current);
                }
            }
        }

        bool canExposeArrayElement(IMistType argument)
        {
            if(!mayExposeArrayElement.TryGetValue(argument, out var possible))
            {
                possible = OwnedTypes.DisciplineOf(argument) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine
                    || Parts(argument).Any(canExposeArrayElement);
                mayExposeArrayElement.Add(argument, possible);
            }

            return possible;
        }

        string rootsOf(IEnumerable<IMistType> arguments)
        {
            return string.Join(";", arguments.Select(rootLabels.Root));
        }

        string arrayRootsOf(IEnumerable<IMistType> arguments)
        {
            return string.Join(";", arguments.Select(rootLabels.ArrayRoot));
        }

        IEnumerable<IMistType[]> writtenArgumentForms(Visit current)
        {
            var scope = current.Scope ?? (current.Definition as DeclaredType)?.Scope;
            var parameters = dependencies.ParametersInScope(scope).OrderBy(identities.Of);
            var arguments = parameters.SelectMany<TypeParameter, IMistType>(
                parameter => parameter.IsPack ? [parameter, new SpreadType(parameter)] : [parameter]).ToArray();
            foreach(var written in WrittenPath(current, includeProjectedReceivers: true))
            {
                arguments = [.. arguments.Select(argument => written.Apply(argument, forms))];
                yield return arguments;
            }
        }

        ClosedTypeUse reached(Visit visit, IMistType type)
        {
            var isArray = type is ConstructedType array && OwnedTypeArguments.IsArray(array.Definition);
            List<IMistType> earlier = [];
            if(visit.Open is { } form)
            {
                foreach(var written in WrittenPath(visit.Parent, includeProjectedReceivers: isArray))
                {
                    form = written.Apply(form, forms);
                    earlier.Add(form);
                }
            }

            var arrayClosing = isArray && visit.Parent is not null ? arrayClosingAt(visit) : null;
            return new ClosedTypeUse(type, visit.Seed.Node!, visit.Seed.BoundIn, visit.Route, visit.Open, visit.HoldsStorage,
                earlier, visit.Parent is not null, visit.DeclarationScope, arrayClosing);
        }

        ArrayClosing arrayClosingAt(Visit visit)
        {
            var bindings = new Dictionary<TypeParameter, IMistType>();
            var unbound = new HashSet<TypeParameter>();
            for(var level = visit; level.Parent is { } enclosing; level = enclosing)
            {
                unbound.UnionWith(dependencies.ParametersInScope(level.DeclarationScope));
                foreach(var (parameter, argument) in enclosing.Substitution.Bindings)
                {
                    if(!Settled(argument, seedParameters))
                    {
                        _ = unbound.Add(parameter);
                        continue;
                    }

                    _ = bindings.TryAdd(parameter, argument);
                }
            }

            unbound.ExceptWith(bindings.Keys);
            return new ArrayClosing(bindings, unbound);
        }

        void add(ClosingUse use, TypeSubstitution substitution, ClosingUse seed, Visit? parent, bool expandDependencies = true)
        {
            // A seed's open parameters can survive substitution, but cannot stand in for missing bindings in a different closing.
            var arrayElementOnly = parent is not null
                && (parent.ArrayElementOnly || !dependencies.ParametersInScope(use.BoundIn).All(substitution.Bindings.ContainsKey));
            var holdsStorage = !arrayElementOnly && (parent?.HoldsStorage ?? true);
            var route = parent?.Route ?? "";
            switch(use)
            {
                case TypeUse typeUse:
                    if(parent?.Type is ConstructedType container)
                    {
                        route += typeUse.RouteFrom(container);
                    }

                    addType(Applied(typeUse.Type, substitution), typeUse.Type, substitution, seed, parent, route, holdsStorage,
                        expandDependencies, typeUse.BoundIn, arrayElementOnly);
                    break;

                case CallableUse callable:
                    var closing = Applied(callable.Closing.Substitution, substitution);
                    if(arrayElementOnly && ReferenceEquals(closing, callable.Closing.Substitution))
                    {
                        break;
                    }

                    foreach(var (parameter, argument) in closing.Bindings)
                    {
                        addType(argument, callable.Closing.Substitution.Bindings.GetValueOrDefault(parameter), substitution, seed, parent, route,
                            holdsStorage, declarationScope: callable.BoundIn, arrayElementOnly: arrayElementOnly);
                    }

                    closedCall?.Invoke(callable.Closing with { Substitution = closing });
                    var receiver = ReceiverOf(callable.Closing.Target, closing, parent is null || Closes(closing) ? interner : forms);
                    if(receiver is not null)
                    {
                        addType(receiver, ReceiverOf(callable.Closing.Target, callable.Closing.Substitution, interner), substitution, seed, parent, route,
                            holdsStorage, declarationScope: callable.BoundIn, arrayElementOnly: arrayElementOnly);
                    }

                    var target = callable.Closing.Target;
                    var parameters = dependencies.CallableParameters(target);
                    if(parameters.Count > 0
                        && (arrayElementOnly || parameters.All(parameter => closing.Bindings.TryGetValue(parameter, out var argument) && Settled(argument, seedParameters))))
                    {
                        pending.Enqueue(new Visit(target, null, null, callable.Closing.Substitution, target,
                            [.. parameters.Select(parameter => closing.Bindings.GetValueOrDefault(parameter) ?? parameter)],
                            closing, seed, parent, route, holdsStorage && !callable.Closing.HasAdaptedStorage,
                            DeclarationScope: callable.BoundIn, ArrayElementOnly: arrayElementOnly, WrittenParent: parent));
                    }

                    break;
            }
        }

        void addType(IMistType type, IMistType? open, TypeSubstitution substitution, ClosingUse seed, Visit? parent, string route,
            bool holdsStorage, bool expandDependencies = true, Scope? declarationScope = null, bool arrayElementOnly = false)
        {
            if(arrayElementOnly && ReferenceEquals(type, open))
            {
                return;
            }

            switch(type)
            {
                case ConstructedType construction:
                    var settled = Settled(construction, seedParameters);
                    if(!settled && (parent is null || ReferenceEquals(construction, open)))
                    {
                        break;
                    }

                    var arraysOnly = arrayElementOnly || !settled;
                    var (written, writtenParent) = writtenReceiver(construction, open, parent);
                    pending.Enqueue(new Visit(construction.Definition, construction, open, written, null, [construction],
                        TypeSubstitution.ForReceiver(construction), seed, parent, route, holdsStorage && !arraysOnly, expandDependencies, declarationScope, arraysOnly,
                        WrittenParent: writtenParent));
                    break;

                case UnionType or ITupleType when !arrayElementOnly && IsClosed(type):
                    var composite = OwnedTypes.Unwrapped(type);
                    pending.Enqueue(new Visit(composite.GetType(), composite, open is null ? null : OwnedTypes.Unwrapped(open), null, null, [composite],
                        TypeSubstitution.Empty, seed, parent, route, holdsStorage, expandDependencies, WrittenParent: parent));
                    break;
            }

            foreach(var (part, openPart) in Parts(type).Zip(openParts(type, open, substitution)))
            {
                addType(part, openPart, substitution, seed, parent, route, holdsStorage, expandDependencies, declarationScope, arrayElementOnly);
            }
        }

        (TypeSubstitution? Written, Visit? Parent) writtenReceiver(ConstructedType closed, IMistType? open, Visit? parent)
        {
            while(open is not null)
            {
                if(open is ConstructedType form && ReferenceEquals(form.Definition, closed.Definition))
                {
                    return (TypeSubstitution.ForReceiver(form), parent);
                }

                if(parent is not { Parent: not null, Written: { } written })
                {
                    break;
                }

                open = written.Apply(open, forms);
                parent = parent.WrittenParent;
            }

            return (null, null);
        }

        IEnumerable<IMistType?> openParts(IMistType type, IMistType? open, TypeSubstitution substitution)
        {
            var parts = Parts(type).ToList();
            if(ReferenceEquals(type, open))
            {
                return parts;
            }

            if(type is UnionType && open is UnionType union)
            {
                return parts.Select(part => union.Constituents.Where(candidate => identities.Same(Applied(candidate, substitution), part)).ToList() is [var single] ? single : null);
            }

            var written = open is not null && open.GetType() == type.GetType() ? Parts(open).ToList() : [];
            return written.Count == parts.Count ? written : parts.Select(_ => (IMistType?)null);
        }
    }

    private IMistType Applied(IMistType type, TypeSubstitution substitution)
    {
        if(Closes(substitution))
        {
            return substitution.Apply(type, interner);
        }

        var form = substitution.Apply(type, forms);
        return IsClosed(form) ? substitution.Apply(type, interner) : form;
    }

    private TypeSubstitution Applied(TypeSubstitution written, TypeSubstitution substitution)
    {
        if(Closes(substitution))
        {
            return written.CloseArguments(substitution, interner);
        }

        var form = written.CloseArguments(substitution, forms);
        return Closes(form) ? written.CloseArguments(substitution, interner) : form;
    }

    private bool Closes(TypeSubstitution substitution)
    {
        if(!closes.TryGetValue(substitution, out var closed))
        {
            closed = substitution.Bindings.Values.All(IsClosed);
            closes.Add(substitution, closed);
        }

        return closed;
    }

    private static ConstructedType? ReceiverOf(Scope target, TypeSubstitution closing, TypeInterner interner)
    {
        var owner = ClosingDependencies.ContainingType(target);
        return owner is null ? null : construct(owner);

        ConstructedType? construct(MistType definition)
        {
            var enclosing = definition.DeclaringType is { } outer ? construct(outer) : null;
            var parameters = (definition as IHasTypeParameters)?.TypeParametersList ?? [];
            return enclosing is not null || parameters.Count > 0
                ? interner.GetOrCreateConstructedType(definition, [.. parameters.Select(parameter => closing.Apply(parameter, interner))], enclosing)
                : null;
        }
    }

    internal static bool IsClosed(IMistType type)
    {
        return Settled(type, new HashSet<TypeParameter>());
    }

    private static bool Settled(IMistType type, IReadOnlySet<TypeParameter> open)
    {
        if(type is ConstructedType { Definition: IHasTypeParameters generic } construction
            && construction.TypeArguments.Count != generic.TypeParametersList.Count)
        {
            return false;
        }

        return type switch
        {
            TypeParameter parameter => open.Contains(parameter),
            PackElementType or SpreadType or ErrorType => false,
            _ => Parts(type).All(part => Settled(part, open)),
        };
    }

    private static IEnumerable<IMistType> Parts(IMistType type)
    {
        return type switch
        {
            ConstructedType { Enclosing: { } enclosing } constructed => constructed.TypeArguments.Prepend(enclosing),
            ConstructedType constructed => constructed.TypeArguments,
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            AnonymousType anonymous => anonymous.Fields.Select(field => field.Type),
            RefinedType refined => TypeSubstitution.NamedDependents(refined.Predicate)
                .Select(parameter => refined.Closing.GetValueOrDefault(parameter) ?? parameter).Prepend(refined.BaseType),
            SpreadType spread => [spread.Operand],
            _ => Declarations.Parts(type),
        };
    }

    private static IEnumerable<IMistType> Positions(ConstructedType type)
    {
        return type.Enclosing is { } enclosing ? type.TypeArguments.Concat(Positions(enclosing)) : type.TypeArguments;
    }

    private static IReadOnlyList<IMistType> PositionsOf(Visit visit)
    {
        return visit.Type is ConstructedType held ? [.. Positions(held)] : visit.Arguments;
    }

    // A growing visit claims one entry per position, so expansions stay within positions times root labels instead of every
    // combination of them; a recursion that does not grow keeps its whole tuple, so a finite family is never merged.
    private static bool Growing(Visit current, IReadOnlyList<IMistType> positions, ClosingIdentity identities)
    {
        for(var earlier = current.Parent; earlier is not null; earlier = earlier.Parent)
        {
            if(ReferenceEquals(earlier.Definition, current.Definition)
                && positions.Zip(PositionsOf(earlier)).Any(pair => Within(pair.Second, pair.First, identities)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Within(IMistType part, IMistType whole, ClosingIdentity identities)
    {
        return Parts(whole).Any(inner => identities.Same(inner, part) || Within(part, inner, identities));
    }

    private static bool Claim<TKey>(Dictionary<TKey, bool> seen, IEnumerable<TKey> keys, bool holdsStorage)
        where TKey : notnull
    {
        var entries = keys.ToList();
        if(entries.All(key => seen.TryGetValue(key, out var judgedStorage) && (judgedStorage || !holdsStorage)))
        {
            return false;
        }

        foreach(var key in entries)
        {
            seen[key] = holdsStorage || seen.GetValueOrDefault(key);
        }

        return true;
    }

    private static bool Recursive(Visit current)
    {
        for(var earlier = current.Parent; earlier is not null; earlier = earlier.Parent)
        {
            if(ReferenceEquals(earlier.Definition, current.Definition))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<TypeSubstitution> WrittenPath(Visit? start, bool includeProjectedReceivers)
    {
        for(var level = start; level is { Parent: not null, Written: { } written }; level = level.WrittenParent)
        {
            if(!includeProjectedReceivers && !ReferenceEquals(level.WrittenParent, level.Parent))
            {
                yield break;
            }

            yield return written;
        }
    }

    private sealed record Visit(object Definition, IMistType? Type, IMistType? Open, TypeSubstitution? Written, Scope? Scope, IReadOnlyList<IMistType> Arguments,
        TypeSubstitution Substitution, ClosingUse Seed, Visit? Parent, string Route, bool HoldsStorage, bool ExpandDependencies = true,
        Scope? DeclarationScope = null, bool ArrayElementOnly = false, int ArrayPathId = 0, Visit? WrittenParent = null);

    private readonly record struct ArrayPath(int Parent, int Specialization, Scope? DeclarationScope, int? Written);
}

internal sealed record ClosedTypeUse(
    IMistType Type, SyntaxNode Node, Scope? BoundIn, string Route, IMistType? Open, bool HoldsStorage, IReadOnlyList<IMistType>? Earlier = null, bool Derived = false,
    Scope? DeclarationScope = null, ArrayClosing? ArrayClosing = null)
{
    public IEnumerable<IMistType> Forms => Open is null ? [] : [Open, .. Earlier ?? []];
}

internal sealed record ArrayClosing(IReadOnlyDictionary<TypeParameter, IMistType> Bindings, IReadOnlySet<TypeParameter> Unbound);

internal abstract record ClosingUse(SyntaxNode? Node, Scope? BoundIn);

internal sealed record CallableUse(MemberClosing Closing) : ClosingUse(Closing.Node, Closing.BoundIn);

internal sealed record TypeUse(IMistType Type, SyntaxNode? Node, Scope? BoundIn, string? Slot = null, bool IsBase = false) : ClosingUse(Node, BoundIn)
{
    public string RouteFrom(ConstructedType container)
    {
        if(Slot is { } name)
        {
            return $", reached from '{TypeDisplay.Mist(container)}' through field '{name}'";
        }

        return IsBase ? $", reached through the base of '{TypeDisplay.Mist(container)}'" : "";
    }
}