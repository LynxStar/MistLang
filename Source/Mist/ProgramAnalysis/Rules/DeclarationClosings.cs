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
        var pending = new Stack<Visit>();
        var identities = new ClosingIdentity();
        var visited = new Dictionary<int, bool>();
        var storage = new ContainmentStorageProjection();
        var sameType = identities.Same;

        // Exhaust each source seed before the next one so transitive uses inherit the earliest source site.
        foreach(var seed in seeds.Where(use => use.Node is not null)
            .OrderBy(use => DiagnosticHelper.ResolveLocation(use.Node!).Location.Path, StringComparer.Ordinal)
            .ThenBy(use => use.Node!.Span.Start))
        {
            add(seed, TypeSubstitution.Empty, seed, parent: null);

            while(pending.TryPop(out var current))
            {
                if(current.Type is UnionType or ITupleType)
                {
                    yield return new ClosedTypeUse(current.Type, current.Seed.Node!, current.Seed.BoundIn, current.Route, current.Open, current.HoldsStorage);
                    continue;
                }

                var key = current.Type is { } closed ? identities.Of(closed) : identities.Of(current.Scope!, current.Arguments);
                if((visited.TryGetValue(key, out var judgedStorage) && (judgedStorage || !current.HoldsStorage)) || Repeats(current, storage, sameType))
                {
                    continue;
                }

                visited[key] = current.HoldsStorage;
                if(current.Type is { } type)
                {
                    yield return new ClosedTypeUse(type, current.Seed.Node!, current.Seed.BoundIn, current.Route, current.Open, current.HoldsStorage);
                }

                var uses = current.Type is ConstructedType construction
                    ? dependencies.Of(construction.Definition)
                    : dependencies.OfCallable(current.Scope);
                foreach(var use in uses.Reverse())
                {
                    add(use, current.Substitution, current.Seed, current);
                }
            }
        }

        void add(ClosingUse use, TypeSubstitution substitution, ClosingUse seed, Visit? parent)
        {
            var holdsStorage = parent?.HoldsStorage ?? true;
            var route = parent?.Route ?? "";
            switch(use)
            {
                case TypeUse typeUse:
                    if(parent?.Type is ConstructedType container)
                    {
                        route += typeUse.RouteFrom(container);
                    }

                    addType(substitution.Apply(typeUse.Type, interner), typeUse.Type, use, seed, parent, route, holdsStorage);
                    break;

                case CallableUse callable:
                    var closing = callable.Closing.Substitution.CloseArguments(substitution, interner);
                    foreach(var (parameter, argument) in closing.Bindings)
                    {
                        addType(argument, callable.Closing.Substitution.Bindings.GetValueOrDefault(parameter), use, seed, parent, route, holdsStorage);
                    }

                    var receiver = ReceiverOf(callable.Closing.Target, closing);
                    if(receiver is not null)
                    {
                        addType(receiver, ReceiverOf(callable.Closing.Target, callable.Closing.Substitution), use, seed, parent, route, holdsStorage);
                    }

                    var target = callable.Closing.Target;
                    var parameters = dependencies.CallableParameters(target);
                    if(parameters.Count > 0
                        && parameters.All(parameter => closing.Bindings.TryGetValue(parameter, out var argument) && IsClosed(argument)))
                    {
                        pending.Push(new Visit(target, null, null, target, parameters.Select(parameter => closing.Bindings[parameter]).ToArray(),
                            closing, seed, use, parent, route, holdsStorage && !callable.Closing.HasAdaptedStorage));
                    }

                    break;
            }
        }

        void addType(IMistType type, IMistType? open, ClosingUse use, ClosingUse seed, Visit? parent, string route, bool holdsStorage)
        {
            switch(type)
            {
                case ConstructedType construction when IsClosed(construction):
                    pending.Push(new Visit(construction.Definition, construction, open, null, [construction],
                        TypeSubstitution.ForReceiver(construction), seed, use, parent, route, holdsStorage));
                    break;

                case UnionType or ITupleType when IsClosed(type):
                    var composite = OwnedTypes.Unwrapped(type);
                    pending.Push(new Visit(composite.GetType(), composite, open is null ? null : OwnedTypes.Unwrapped(open), null, [composite],
                        TypeSubstitution.Empty, seed, use, parent, route, holdsStorage));
                    break;
            }

            foreach(var (part, openPart) in Parts(type).Zip(OpenParts(type, open)).Reverse())
            {
                addType(part, openPart, use, seed, parent, route, holdsStorage);
            }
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
        if(type is ConstructedType { Definition: IHasTypeParameters generic } construction
            && construction.TypeArguments.Count != generic.TypeParametersList.Count)
        {
            return false;
        }

        return type is not (TypeParameter or PackElementType or SpreadType or ErrorType) && Parts(type).All(IsClosed);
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

    private static IEnumerable<IMistType?> OpenParts(IMistType type, IMistType? open)
    {
        var parts = Parts(type).ToList();
        if(ReferenceEquals(type, open))
        {
            return parts;
        }

        var openParts = open is not null && open.GetType() == type.GetType() ? Parts(open).ToList() : [];
        return openParts.Count == parts.Count ? openParts : parts.Select(_ => (IMistType?)null);
    }

    private static bool Repeats(Visit current, ContainmentStorageProjection storage, Func<IMistType, IMistType, bool> sameType)
    {
        for(var earlier = current.Parent; earlier is not null; earlier = earlier.Parent)
        {
            if(ReferenceEquals(earlier.Edge, current.Edge) && Matches(earlier, current, storage, sameType)
                && earlier.Parent is { } previous && current.Parent is { } parent && Matches(previous, parent, storage, sameType))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Matches(Visit earlier, Visit later, ContainmentStorageProjection storage, Func<IMistType, IMistType, bool> sameType)
    {
        if(!ReferenceEquals(earlier.Definition, later.Definition))
        {
            return false;
        }

        if(earlier.Type is ConstructedType first && later.Type is ConstructedType second)
        {
            return ClosedContainment.RepeatsArgument(first, second, sameType) && storage.SameArguments(first, second);
        }

        return earlier.Arguments.Count == later.Arguments.Count && earlier.Arguments.Zip(later.Arguments).All(pair =>
            ClosedContainment.RepeatsArgument(pair.First, pair.Second, sameType) && storage.Same(pair.First, pair.Second));
    }

    private sealed record Visit(object Definition, IMistType? Type, IMistType? Open, Scope? Scope, IReadOnlyList<IMistType> Arguments,
        TypeSubstitution Substitution, ClosingUse Seed, ClosingUse Edge, Visit? Parent, string Route, bool HoldsStorage);
}

internal sealed record ClosedTypeUse(IMistType Type, SyntaxNode Node, Scope? BoundIn, string Route, IMistType? Open, bool HoldsStorage);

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