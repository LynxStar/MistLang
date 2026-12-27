using System.Collections.Immutable;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What a <c>with</c> scope holds, and which Place a name or a context read means under one (ownership-v3
/// Requirement 20). A scope that takes its value has a Place of its own, so the holder table refuses a Move
/// through either name, and its exit is the scope's own act: the End there is made as the owner, never through
/// the <c>borrowed</c> holder the names use. A nested body is its own member for all of this: a scope outside
/// it renames nothing inside, and a context read inside is what the view says the body reads from its caller.
/// </summary>
internal static partial class UsesTable
{
    internal static Place Named(object node, Place place, BodyView view)
    {
        var named = place.Root is LocalVariable { IsClauseBound: true } clause && Inherited(clause.Type, view) is { } read
            ? Rerooted(place, new Place(clause), read)
            : place;

        foreach(var scope in Enclosing(node, view).Reverse().Where(scope => HoldsOwned(scope, view)))
        {
            foreach(var source in Operand(scope.Value, view).Places.Where(source => source == named || source.IsAncestorOf(named)).Take(1))
            {
                named = Rerooted(named, source, PlaceOf(scope, view));
            }
        }

        return named;
    }

    internal static ImmutableArray<Use> ContextArguments(MemberSignature called, object at, BodyView view, object? through = null)
    {
        var uses = ImmutableArray.CreateBuilder<Use>();

        foreach(var read in called.Reads)
        {
            if(InContext(read, at, view) is { } held)
            {
                var holder = view.HolderOf(held);

                uses.Add(new Use(held, holder, read.Tier == Holder.Frozen && holder == Holder.ReadonlyRef ? UseAction.LiveView : Lends(read.Tier) ?? UseAction.Borrow, at, Role: UseRole.Installed, For: new ReadThrough(read.Type, through ?? Reached(read, view))));
            }
        }

        return uses.ToImmutable();
    }

    private static object? Reached(ContextRead read, BodyView view)
    {
        var through = read.Through;

        while(through is AsyncBlockExpression block && view.Signatures.Of(block).Reads.FirstOrDefault(inner => ContextKeys.Same(inner.Type, read.Type)) is { Through: { } nearer })
        {
            through = nearer;
        }

        return through;
    }

    internal static ConcreteType? Deriving(Constructor chaining)
    {
        return chaining.ChainKind == ConstructorChainKind.This ? null : chaining.DeclaringType as ConcreteType;
    }

    internal static MemberSignature ClosedByChain(MemberSignature chained, ConcreteType? deriving)
    {
        var closing = TypeSubstitution.ForReceiver(deriving?.BaseType as ConstructedType);

        return ReferenceEquals(closing, TypeSubstitution.Empty)
            ? chained
            : chained with { Reads = [.. chained.Reads.Select(read => read with { Type = closing.Apply(read.Type, interner: null) })] };
    }

    internal static ImmutableArray<Call> WithExit(WithBlockStatement installation, BodyView view)
    {
        var holder = Operand(installation.Value, view);
        var taken = TakesValue(installation, view);

        return [.. Releasing(installation, holder, taken, view), .. Finished(installation.Value, view, taken: taken ? holder.Places : [])];
    }

    private static ImmutableArray<Call> Releasing(WithBlockStatement installation, Stands holder, bool taken, BodyView view)
    {
        if(!HoldsOwned(installation, view))
        {
            return [];
        }

        if(!taken)
        {
            return [new Call { Releases = [Until(installation)] }];
        }

        if(holder.As == StandsAs.Places && Drops(installation.Value.Type, view, out var constrained).Count == 0 && !constrained)
        {
            return [new Call { Uses = Takes.By(holder, UseAction.Replace, installation.Value, view, role: UseRole.Installed) }];
        }

        var ended = new Use(PlaceOf(installation, view), Holder.Owner, UseAction.End, installation, Role: UseRole.Installed);

        return [new Call { Uses = [ended, .. DropReads(installation.Value.Type, installation, view)] }];
    }

    internal static bool TakesValue(WithBlockStatement scope, BodyView view)
    {
        var value = Operand(scope.Value, view);

        return HoldsOwned(scope, view) && value.As switch
        {
            StandsAs.Temporary => true,
            StandsAs.Places => value.Leases.IsEmpty && value.Places.All(place => IsOwned(place, view)),
            _ => false,
        };
    }

    private static ImmutableArray<Call> Installing(WithBlockStatement scope, BodyView view)
    {
        var value = Operand(scope.Value, view);

        if(!HoldsOwned(scope, view))
        {
            return Shares(value, scope.Value, scope.KeyType, view)
                ? Takes.After([value], new Call { Refused = [Sharing(scope.Value, (object?)scope.Binding ?? scope.KeyType, scope.KeyType, view)] })
                : Takes.After([value]);
        }

        var held = PlaceOf(scope, view);
        var uses = TakesValue(scope, view)
            ? Takes.By(value, UseAction.Move, scope.Value, view, role: UseRole.Installed)
            : Takes.By(value, Lends(view.HolderOf(held)) ?? UseAction.Borrow, scope.Value, view, Until(scope), UseRole.Installed);

        return Takes.After([value], new Call { Uses = uses, Starts = [held] });
    }

    // A scope whose key is an Ordinary_Type would hand its value out as a Shared_Reference, to its binding and to every
    // reader of that key, so it holds nothing: the installation is refused and its source keeps its state (Requirement 2.4).
    private static bool HoldsOwned(WithBlockStatement scope, BodyView view)
    {
        return view.IsOwnedValue(scope.Value.Type) && (scope.KeyType is ErrorType || OwnedTypes.IsOwnedType(scope.KeyType, view.Clones));
    }

    private static bool IsOwned(Place place, BodyView view)
    {
        return !place.IsField && place.Root switch
        {
            LocalVariable local when view.DeclarationOf(local) is WithBlockStatement outer => TakesValue(outer, view),
            Installed { Scope: WithBlockStatement outer } => TakesValue(outer, view),
            var root => !ReferenceEquals(root, BodyView.ThisRoot) && view.HolderOf(place) == Holder.Owner,
        };
    }

    private static Place PlaceOf(WithBlockStatement scope, BodyView view)
    {
        if(scope.Binding is { } binding)
        {
            return new Place(binding);
        }

        if(TakesValue(scope, view))
        {
            return new Place(new Installed(scope, Holder.Borrowed));
        }

        var weakest = Operand(scope.Value, view).Places.Any(source => view.HolderOf(source) == Holder.ReadonlyRef) ? Holder.ReadonlyRef : Holder.Frozen;

        return new Place(view.Context.FirstOrDefault(held => ReferenceEquals(held.Scope, scope)) ?? new Installed(scope, weakest));
    }

    private static object Until(WithBlockStatement scope)
    {
        return (object?)scope.Binding ?? scope;
    }

    // A read that no scope of the body installs and the member is not yet known to make still has a Place, rooted at
    // its type and held at the Tier it asks, so the body check finds it and no holder refuses it; the signature pass
    // hands it in on its next pass, where every use of that type meets in the one inherited Place.
    private static Place? InContext(ContextRead read, object at, BodyView view)
    {
        foreach(var scope in Enclosing(at, view))
        {
            if(ContextKeys.Same(scope.KeyType, read.Type))
            {
                return HoldsOwned(scope, view) ? PlaceOf(scope, view) : null;
            }
        }

        return Inherited(read.Type, view) ?? (view.IsOwnedValue(read.Type) ? new Place(new Installed(read.Type, read.Tier)) : null);
    }

    private static Place? Inherited(IMistType type, BodyView view)
    {
        return view.Context.FirstOrDefault(held => held.Scope is IMistType read && ContextKeys.Same(read, type)) is { } held ? new Place(held) : null;
    }

    private static IEnumerable<WithBlockStatement> Enclosing(object node, BodyView view)
    {
        var inner = node is LocalVariable local ? view.DeclarationOf(local) : node;

        while(inner is not null && view.Taker(inner) is { } taker and not (LambdaExpression or LocalFunctionStatement or AsyncBlockExpression))
        {
            if(taker is WithBlockStatement scope && ReferenceEquals(scope.Body, inner))
            {
                yield return scope;
            }

            inner = taker;
        }
    }

    private static MemberSignature ReadAt(MemberSignature called, object? member, object at)
    {
        var closed = at switch
        {
            InvocationExpression call when ReferenceEquals(call.Method, member) => call.ContextTypes,
            NewExpression creation when ReferenceEquals(creation.Constructor, member) => creation.ContextTypes,
            FunctionReferenceExpression reference when ReferenceEquals(reference.Method, member) => reference.ContextTypes,
            BinaryExpression applied when ReferenceEquals(applied.Operator, member) => ClosedBy(applied.OperatorClosing, applied.Operator),
            UnaryExpression applied when ReferenceEquals(applied.Operator, member) => ClosedBy(applied.OperatorClosing, applied.Operator),
            CompoundAssignmentExpression applied when ReferenceEquals(applied.Operator, member) => ClosedBy(applied.OperatorClosing, applied.Operator),
            CastExpression cast when ReferenceEquals(cast.Operator, member) => ClosedBy(cast.OperatorClosing, cast.Operator),
            ImplicitConversionExpression conversion when ReferenceEquals(conversion.Operator, member) => ClosedBy(conversion.OperatorClosing, conversion.Operator),
            _ => [],
        };

        if(closed.Count == 0 || member is not Method method)
        {
            return called;
        }

        var declared = (method.SourceDeclaration ?? method).ContextBindingsList;

        return called with
        {
            Reads = [.. called.Reads.Select(read => declared.FindIndex(binding => ContextKeys.Same(binding.ContextType, read.Type)) is var clause and >= 0 && clause < closed.Count ? read with { Type = closed[clause] } : read)],
        };
    }

    private static IReadOnlyList<IMistType> ClosedBy(TypeSubstitution closing, Method? applied)
    {
        return ContextBinding.TypesOf(applied, type => closing.Apply(type, interner: null));
    }

    private static Place Rerooted(Place place, Place from, Place to)
    {
        return new Place(to.Root, [.. to.Path, .. place.Path.Skip(from.Path.Length)]);
    }

    private static MemberSignature ReadTogether(IEnumerable<MemberSignature> members)
    {
        var reads = new List<ContextRead>();

        foreach(var read in members.SelectMany(member => member.Reads))
        {
            var known = reads.FindIndex(held => ContextKeys.Same(held.Type, read.Type));

            if(known < 0)
            {
                reads.Add(read);
            }
            else if(reads[known].Tier == Holder.Frozen)
            {
                reads[known] = read;
            }
        }

        return MemberSignature.Nothing with { Reads = [.. reads] };
    }

    // A null entry is a drop that runs and that the model names no member for. A constrained parameter requires
    // release even if its candidates name no drops. A declared Drop() still owes its slots and its base's drop. A value
    // typed as a class may be any subclass of it, one typed by an abstract type that declares Drop() may be any type
    // of the program that conforms to it, and a value a Drop() hands back is dropped in turn. A type is
    // expanded once in one lookup and told by its structure, because closing a field's type builds a new type each
    // time. Only a definition met inside its own expansion is cut: the same closing adds nothing, and another
    // answers by its arguments, or a field that closes its own type over an ever larger argument would never repeat
    // a type. That names every drop its fields could hold and may name one none holds. A closing met beside the
    // first is expanded afresh, so two closings held side by side answer the same in either order.
    internal static List<Method?> Drops(IMistType type, BodyView view)
    {
        return Drops(type, view, out _);
    }

    private static List<Method?> Drops(IMistType type, BodyView view, out bool constrained)
    {
        var within = new List<IMistType>();
        var expanded = new List<IMistType>();
        var requiresRelease = false;
        var drops = collect(type);
        constrained = requiresRelease;
        return drops;

        List<Method?> collect(IMistType part)
        {
            var value = Inner(part);

            if(PurityJudge.DefinitionOf(value) is MemberType met && within.Exists(outer => ReferenceEquals(PurityJudge.DefinitionOf(outer), met)))
            {
                return within.Exists(outer => ContextKeys.Same(outer, value)) ? [] : each(Closing(value));
            }

            if(expanded.Exists(known => ContextKeys.Same(known, value)))
            {
                return [];
            }

            expanded.Add(value);

            if(value is TypeParameter parameter)
            {
                if(!DropCandidates.RequiresDrop(parameter))
                {
                    return [];
                }

                requiresRelease = true;
                return each(view.Clones.DropCandidates.For(parameter));
            }

            within.Add(value);

            try
            {
                return value switch
                {
                    UnionType union => each(union.Constituents),
                    ITupleType tuple => each(tuple.ElementTypes),
                    _ => Expanded(value, view, collect),
                };
            }
            finally
            {
                within.RemoveAt(within.Count - 1);
            }
        }

        List<Method?> each(IEnumerable<IMistType> parts)
        {
            return [.. parts.SelectMany(collect)];
        }
    }

    private static List<Method?> Expanded(IMistType value, BodyView view, Func<IMistType, List<Method?>> collect)
    {
        var drops = new List<Method?>();
        var asked = walk(PurityJudge.DefinitionOf(value) as MemberType, TypeSubstitution.ForReceiver(value as ConstructedType), []);

        foreach(var subclass in asked is [ConcreteType held, ..] ? view.Clones.SubclassesOf(held) : [])
        {
            _ = walk(subclass, TypeSubstitution.Empty, asked);
        }

        foreach(var conformer in asked is [AbstractType declared, ..] && declared.MethodsList.Exists(OwnedTypes.IsDrop) ? view.Clones.ConformersOf(declared) : [])
        {
            drops.AddRange(collect(conformer));
            drops.AddRange(conformer.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<MethodMapping>().Where(mapping => OwnedTypes.IsDrop(mapping.Target)).Select(mapping => mapping.Source));
        }

        return drops;

        List<MemberType> walk(MemberType? declared, TypeSubstitution closing, List<MemberType> above)
        {
            var walked = new List<MemberType>();

            while(declared is not null && !walked.Contains(declared) && !above.Contains(declared))
            {
                var concrete = declared as ConcreteType;
                walked.Add(declared);

                if((declared.MethodsList.Find(OwnedTypes.IsDrop) ?? concrete?.SynthesizedDrop) is { } written)
                {
                    drops.Add(written);
                    drops.AddRange(collect(closing.Apply(written.ReturnType, interner: null)));
                }

                if(concrete is { HasDrop: true })
                {
                    drops.Add(PurityJudge.Drops(view.Graphs.Clones, concrete, awaitable: false).Select(drop => drop.Drop).FirstOrDefault());
                }

                drops.AddRange((concrete is null ? [] : InstanceStorage.Of(concrete)).SelectMany(slot => collect(closing.Apply(slot.Type, interner: null))));

                var inherited = concrete?.BaseType is { } named ? closing.Apply(named, interner: null) : null;
                closing = TypeSubstitution.ForReceiver(inherited as ConstructedType);
                declared = inherited is null ? null : PurityJudge.DefinitionOf(inherited) as MemberType;
            }

            return walked;
        }
    }

    private static IEnumerable<IMistType> Closing(IMistType? type)
    {
        return type switch
        {
            ConstructedType closed => [.. closed.TypeArguments, .. Closing(closed.Enclosing)],
            MemberType open => [.. open.TypeParametersList, .. Closing(open.DeclaringType)],
            _ => [],
        };
    }
}