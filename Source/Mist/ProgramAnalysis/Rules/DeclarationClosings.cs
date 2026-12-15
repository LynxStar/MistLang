using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class DeclarationClosings(ClosingDependencies dependencies, TypeInterner interner)
{
    public IEnumerable<ClosedTypeUse> Reach(IEnumerable<ClosingUse> seeds)
    {
        var pending = new Queue<Visit>();
        var identities = new ClosingIdentity();
        var visited = new Dictionary<(int Identity, bool ArrayElementOnly), bool>();
        var rootLabels = new ClosingRootLabels();
        var expanded = new Dictionary<(object Definition, string Roots, bool ArrayElementOnly), bool>();
        var grown = new Dictionary<(object Definition, int Position, string Root, bool ArrayElementOnly), bool>();
        IReadOnlySet<TypeParameter> seedParameters = new HashSet<TypeParameter>();

        // Exhaust each source seed before the next one so transitive uses inherit the earliest source site.
        foreach(var seed in seeds.Where(use => use.Node is not null)
            .OrderBy(use => DiagnosticHelper.ResolveLocation(use.Node!).Location.Path, StringComparer.Ordinal)
            .ThenBy(use => use.Node!.Span.Start))
        {
            seedParameters = dependencies.ParametersInScope(seed.BoundIn);
            expanded.Clear();
            grown.Clear();
            add(seed, TypeSubstitution.Empty, seed, parent: null);

            while(pending.TryDequeue(out var current))
            {
                var arrayElement = current.ArrayElementOnly && current.Type is ConstructedType arrayOnly && OwnedTypeArguments.IsArray(arrayOnly.Definition);
                if(current.Type is { } immediate && (immediate is UnionType or ITupleType || arrayElement))
                {
                    yield return reached(current, immediate);
                    continue;
                }

                var identity = current.Type is { } closed ? identities.Of(closed) : identities.Of(current.Scope!, current.Arguments);
                var key = (identity, current.ArrayElementOnly);
                if(visited.TryGetValue(key, out var judgedStorage) && (judgedStorage || !current.HoldsStorage))
                {
                    // Distinct declaration uses can first expose a refusal for the same resulting array type.
                    if(current is { Parent: not null, Type: ConstructedType array, Open: ConstructedType open }
                        && !ReferenceEquals(array, open) && OwnedTypeArguments.IsArray(array.Definition))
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

                visited[key] = current.HoldsStorage;
                if(Recursive(current))
                {
                    var positions = PositionsOf(current);
                    var fresh = Growing(current, positions, identities)
                        ? Claim(grown, positions.Select((argument, index) => (current.Definition, index, rootLabels.Root(argument), current.ArrayElementOnly)), current.HoldsStorage)
                        : Claim(expanded, [(current.Definition, string.Join(";", positions.Select(rootLabels.Root)), current.ArrayElementOnly)], current.HoldsStorage);
                    if(!fresh)
                    {
                        if(current.Scope is { } scope)
                        {
                            foreach(var localType in dependencies.OfCallable(scope).OfType<TypeUse>())
                            {
                                add(localType, current.Substitution, current.Seed, current, expandDependencies: false);
                            }
                        }

                        continue;
                    }
                }

                var uses = current.Type is ConstructedType construction
                    ? dependencies.Of(construction.Definition)
                    : dependencies.OfCallable(current.Scope);
                foreach(var dependency in uses)
                {
                    add(dependency, current.Substitution, current.Seed, current);
                }
            }
        }

        ClosedTypeUse reached(Visit visit, IMistType type)
        {
            List<IMistType> earlier = [];
            var form = visit.Open;
            for(var level = visit.Parent; form is not null && level is { Parent: not null, Written: { } written }; level = level.Parent)
            {
                form = written.Apply(form, interner);
                earlier.Add(form);
            }

            return new ClosedTypeUse(type, visit.Seed.Node!, visit.Seed.BoundIn, visit.Route, visit.Open, visit.HoldsStorage,
                earlier, visit.Parent is not null, visit.DeclarationScope, visit.Parent?.Substitution, visit.ArrayElementOnly);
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

                    addType(substitution.Apply(typeUse.Type, interner), typeUse.Type, substitution, seed, parent, route, holdsStorage,
                        expandDependencies, typeUse.BoundIn, arrayElementOnly);
                    break;

                case CallableUse callable:
                    var closing = callable.Closing.Substitution.CloseArguments(substitution, interner);
                    if(arrayElementOnly && ReferenceEquals(closing, callable.Closing.Substitution))
                    {
                        break;
                    }

                    foreach(var (parameter, argument) in closing.Bindings)
                    {
                        addType(argument, callable.Closing.Substitution.Bindings.GetValueOrDefault(parameter), substitution, seed, parent, route,
                            holdsStorage, declarationScope: callable.BoundIn, arrayElementOnly: arrayElementOnly);
                    }

                    var receiver = ReceiverOf(callable.Closing.Target, closing);
                    if(receiver is not null)
                    {
                        addType(receiver, ReceiverOf(callable.Closing.Target, callable.Closing.Substitution), substitution, seed, parent, route,
                            holdsStorage, declarationScope: callable.BoundIn, arrayElementOnly: arrayElementOnly);
                    }

                    var target = callable.Closing.Target;
                    var parameters = dependencies.CallableParameters(target);
                    if(parameters.Count > 0
                        && (arrayElementOnly || parameters.All(parameter => closing.Bindings.TryGetValue(parameter, out var argument) && Settled(argument, seedParameters))))
                    {
                        pending.Enqueue(new Visit(target, null, null, callable.Closing.Substitution, target,
                            [.. parameters.Select(parameter => closing.Bindings.GetValueOrDefault(parameter) ?? parameter)],
                            closing, seed, parent, route, holdsStorage && !callable.Closing.HasAdaptedStorage, ArrayElementOnly: arrayElementOnly));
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
                case ConstructedType construction when arrayElementOnly && open is ConstructedType { TypeArguments: [var openElement, ..] }
                    && construction.TypeArguments is [var element, ..] && !ReferenceEquals(element, openElement)
                    && OwnedTypeArguments.IsArray(construction.Definition) && Settled(element, seedParameters):
                    pending.Enqueue(new Visit(construction.Definition, construction, open, null, null, [construction],
                        TypeSubstitution.Empty, seed, parent, route, HoldsStorage: false, ExpandDependencies: false,
                        DeclarationScope: declarationScope, ArrayElementOnly: true));
                    break;

                case ConstructedType construction when Settled(construction, seedParameters)
                    && (!arrayElementOnly || !OwnedTypeArguments.IsArray(construction.Definition)):
                    var written = open is ConstructedType form && ReferenceEquals(form.Definition, construction.Definition) ? TypeSubstitution.ForReceiver(form) : null;
                    pending.Enqueue(new Visit(construction.Definition, construction, open, written, null, [construction],
                        TypeSubstitution.ForReceiver(construction), seed, parent, route, holdsStorage, expandDependencies, declarationScope, arrayElementOnly));
                    break;

                case UnionType or ITupleType when !arrayElementOnly && IsClosed(type):
                    var composite = OwnedTypes.Unwrapped(type);
                    pending.Enqueue(new Visit(composite.GetType(), composite, open is null ? null : OwnedTypes.Unwrapped(open), null, null, [composite],
                        TypeSubstitution.Empty, seed, parent, route, holdsStorage, expandDependencies));
                    break;
            }

            foreach(var (part, openPart) in Parts(type).Zip(openParts(type, open, substitution)))
            {
                addType(part, openPart, substitution, seed, parent, route, holdsStorage, expandDependencies, declarationScope, arrayElementOnly);
            }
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
                return parts.Select(part => union.Constituents.Where(candidate => identities.Same(substitution.Apply(candidate, interner), part)).ToList() is [var single] ? single : null);
            }

            var written = open is not null && open.GetType() == type.GetType() ? Parts(open).ToList() : [];
            return written.Count == parts.Count ? written : parts.Select(_ => (IMistType?)null);
        }
    }

    private ConstructedType? ReceiverOf(Scope target, TypeSubstitution closing)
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

    private sealed record Visit(object Definition, IMistType? Type, IMistType? Open, TypeSubstitution? Written, Scope? Scope, IReadOnlyList<IMistType> Arguments,
        TypeSubstitution Substitution, ClosingUse Seed, Visit? Parent, string Route, bool HoldsStorage, bool ExpandDependencies = true,
        Scope? DeclarationScope = null, bool ArrayElementOnly = false);
}

internal sealed record ClosedTypeUse(
    IMistType Type, SyntaxNode Node, Scope? BoundIn, string Route, IMistType? Open, bool HoldsStorage, IReadOnlyList<IMistType>? Earlier = null, bool Derived = false,
    Scope? DeclarationScope = null, TypeSubstitution? DeclarationClosing = null, bool ArrayElementOnly = false)
{
    public IEnumerable<IMistType> Forms => Open is null ? [] : [Open, .. Earlier ?? []];
}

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