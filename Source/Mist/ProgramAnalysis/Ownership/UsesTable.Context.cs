using System.Collections.Immutable;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

    internal static ImmutableArray<Use> ContextArguments(MemberSignature called, object at, BodyView view)
    {
        var uses = ImmutableArray.CreateBuilder<Use>();

        foreach(var read in called.Reads)
        {
            if(InContext(read.Type, at, view) is { } held)
            {
                var holder = view.HolderOf(held);

                uses.Add(new Use(held, holder, read.Tier == Holder.Frozen && holder == Holder.ReadonlyRef ? UseAction.LiveView : Lending(read.Tier), at, Role: UseRole.Installed));
            }
        }

        return uses.ToImmutable();
    }

    internal static ImmutableArray<Call> WithExit(WithBlockStatement installation, BodyView view)
    {
        if(!HoldsOwned(installation, view))
        {
            return [];
        }

        if(!TakesValue(installation, view))
        {
            return [new Call { Releases = [Until(installation)] }];
        }

        var holder = Operand(installation.Value, view);
        var drops = Drops(installation.Value.Type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance)).ToList();

        if(holder.As == StandsAs.Places && drops.Count == 0)
        {
            return [new Call { Uses = Takes.By(holder, UseAction.Replace, installation.Value, view, role: UseRole.Installed) }];
        }

        var ended = new Use(PlaceOf(installation, view), Holder.Owner, UseAction.End, installation, Role: UseRole.Installed);

        return [new Call { Uses = [ended, .. ContextArguments(ReadTogether(drops.OfType<Method>().Select(view.Signatures.Of)), installation, view)] }];
    }

    internal static bool TakesValue(WithBlockStatement scope, BodyView view)
    {
        var value = Operand(scope.Value, view);

        return HoldsOwned(scope, view) && value.As switch
        {
            StandsAs.Temporary => true,
            StandsAs.Places => value.Places.All(place => IsOwned(place, view)),
            _ => false,
        };
    }

    private static ImmutableArray<Call> Installing(WithBlockStatement scope, BodyView view)
    {
        var value = Operand(scope.Value, view);

        if(!HoldsOwned(scope, view))
        {
            return Takes.After([value]);
        }

        var held = PlaceOf(scope, view);
        var uses = TakesValue(scope, view)
            ? Takes.By(value, UseAction.Move, scope.Value, view, role: UseRole.Installed)
            : Takes.By(value, Lending(view.HolderOf(held)), scope.Value, view, Until(scope), UseRole.Installed);

        return Takes.After([value], new Call { Uses = uses, Starts = [held] });
    }

    private static bool HoldsOwned(WithBlockStatement scope, BodyView view)
    {
        return view.IsOwnedValue(scope.Value.Type);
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

    private static UseAction Lending(Holder tier)
    {
        return tier switch
        {
            Holder.ReadonlyRef => UseAction.LiveView,
            Holder.Frozen => UseAction.Freeze,
            Holder.BorrowedRef => UseAction.SlotBorrow,
            _ => UseAction.Borrow,
        };
    }

    private static Place? InContext(IMistType type, object at, BodyView view)
    {
        foreach(var scope in Enclosing(at, view))
        {
            if(ContextKeys.Same(scope.KeyType, type))
            {
                return HoldsOwned(scope, view) ? PlaceOf(scope, view) : null;
            }
        }

        return Inherited(type, view);
    }

    private static Place? Inherited(IMistType type, BodyView view)
    {
        return view.Context.FirstOrDefault(held => held.Scope is IMistType read && ContextKeys.Same(read, type)) is { } held ? new Place(held) : null;
    }

    private static IEnumerable<WithBlockStatement> Enclosing(object node, BodyView view)
    {
        var inner = node;

        while(view.Taker(inner) is { } taker and not (LambdaExpression or LocalFunctionStatement or AsyncBlockExpression))
        {
            if(taker is WithBlockStatement scope && ReferenceEquals(scope.Body, inner))
            {
                yield return scope;
            }

            inner = taker;
        }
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

    // A null entry is a drop that runs and that the model names no member for. It counts all the same: only an
    // empty answer hands the value back to its holder.
    private static IEnumerable<Method?> Drops(IMistType type, HashSet<IMistType> seen)
    {
        var value = Inner(type);

        if(!seen.Add(value))
        {
            return [];
        }

        IEnumerable<IMistType>? parts = value switch
        {
            UnionType union => union.Constituents,
            ITupleType tuple => tuple.ElementTypes,
            _ => null,
        };

        if(parts is not null)
        {
            return [.. parts.SelectMany(part => Drops(part, seen))];
        }

        var declarations = new List<ConcreteType>();

        for(var current = Definition(value); current is not null && !declarations.Contains(current); current = Definition(current.BaseType))
        {
            declarations.Add(current);
        }

        foreach(var declared in declarations)
        {
            if((declared.MethodsList.Find(IsDrop) ?? declared.SynthesizedDrop) is { } written)
            {
                return [written];
            }

            if(declared.HasDrop)
            {
                return [PurityJudge.Drops(declared, awaitable: false).Select(drop => drop.Drop).FirstOrDefault()];
            }
        }

        return [.. declarations.SelectMany(declared => declared.FieldsList).Where(field => !field.Modifiers.IsStatic)
            .SelectMany(field => Drops(value is ConstructedType closing ? TypeSubstitution.ForReceiver(closing).Apply(field.Type, interner: null) : field.Type, seen))];
    }

    private static bool IsDrop(Method method)
    {
        return method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false };
    }
}