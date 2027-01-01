using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The statement rows. A name is declared from a value in one place, <see cref="Bound"/>, whether a declaration, a
/// deconstruction or a <c>foreach</c> declares it, so the three cannot disagree on what a Tier takes from its
/// source. A statement with no End step of its own ends its full expression on the step it does have (ownership-v3
/// design, "Every other end falls on a step the graph has today"); <see cref="Ends"/> holds every other end.
/// </summary>
internal static partial class UsesTable
{
    private static Row[] Declarations()
    {
        return
        [
            Row.For<LocalDeclarationStatement>((_, _) => Stands.Nothing, (node, _, view) => Declaring(node, view)),
            Row.For<TupleDeconstructionStatement>((_, _) => Stands.Nothing, Deconstructing),
            Row.For<RefRebindStatement>((_, _) => Stands.Nothing, (node, _, view) => Rebinding(node, view)),
            Row.Inert<ExpressionStatement>(Stands.Nothing).PreservingGuardsOnEvaluation(),
            Row.For<ReturnStatement>((_, _) => Stands.Nothing, (node, _, view) => Returning(node, view)),
            Row.Inert<Block>(Stands.Nothing).PreservingGuardsOnEvaluation(),
            Row.Inert<ForStatement>(Stands.Nothing),
            Row.Inert<IfStatement>(Stands.Nothing).PreservingGuardsOnEvaluation(),
            Row.Inert<WhileStatement>(Stands.Nothing),
            Row.For<ForEachStatement>((_, _) => Stands.Nothing, Iterating),
            Row.Inert<BreakStatement>(Stands.Nothing),
        ];
    }

    private static UseAction? Lends(Holder tier)
    {
        return OwnershipTable.Lends(tier);
    }

    private static bool HoldsValue(LocalVariable name, Place place, BodyView view, Stands? source = null)
    {
        if(view.HolderOf(place) != Holder.Borrowed || !RunsInPlace(name.Type))
        {
            return false;
        }

        if(!Located(name, view))
        {
            return true;
        }

        if(source is null && view.DeclarationOf(name) is LocalDeclarationStatement { Initializer: { } initializer })
        {
            source = Operand(initializer, view);
        }

        return source is { As: StandsAs.Temporary };
    }

    private static Lending? LenderOf(Expression named, BodyView view)
    {
        return Operands.Unwrapped(named) is LocalReferenceExpression { Local: var local } ? PendingLender(local, named, view) : null;
    }

    // A local named inside its own initializer is bound to nothing yet. Asking what that initializer granted would
    // ask the row that is naming the local again, so the answer there is given without reading the initializer.
    private static Lending? PendingLender(LocalVariable local, object at, BodyView view)
    {
        var initializer = (view.DeclarationOf(local) as LocalDeclarationStatement)?.Initializer;

        for(var inside = initializer is null ? null : at; inside is not null; inside = view.Taker(inside))
        {
            if(ReferenceEquals(inside, initializer))
            {
                return null;
            }
        }

        return Lender(local, view);
    }

    private static bool NamesOwnedLocation(Stands value, Expression named, BodyView view)
    {
        return value.Places.Any(place => place.IsField) || HandsOwned(value, named, view);
    }

    internal static bool IsHeldByAName(Place place)
    {
        return place.Root is LocalVariable or Installed or Field { } or Property || ReferenceEquals(place.Root, BodyView.ThisRoot);
    }

    private static Call RefusedAt(RowReason reason, object at, object? subject, params Place[] starts)
    {
        return RefusedAt(new RowRefusal(reason, at, subject), starts);
    }

    private static Call RefusedAt(RowRefusal refusal, params Place[] starts)
    {
        return new Call { Starts = [.. starts], Refused = [refusal] };
    }

    private static ImmutableArray<Call> Declaring(LocalDeclarationStatement node, BodyView view)
    {
        var local = node.Local;
        var place = Named(node, new Place(local), view);

        if(SourceBinding.Of(node) is not { Source: var initializer } binding)
        {
            return Lends(view.HolderOf(place)) is not null && LocalTiers.Applies(local, view.HolderOf(place), view.Clones, name => BoundFromLease(name, view))
                ? [RefusedAt(RowReason.LeaseOfUnownedValue, node, local, place)]
                : [new Call { Starts = [place] }];
        }

        if(initializer is InvocationExpression { Method.ReturnsWholeLoan: true } or ReplaceExpression { DisplacesLoan: true })
        {
            return [new Call { Starts = [place], BindingTierLimit = Holder.Borrowed }];
        }

        var value = Operand(initializer, view);
        var bound = binding.BindsReference && Aliasing(local, place, value, initializer, view) is { } alias
            ? Takes.After([value], alias)
            : Bound(local, value, HandsOwned(value, initializer, view), initializer, node, view);
        ImmutableArray<Call> held = BindsPendingTask(local, view) ? [new Call { Uses = [new Use(place, view.HolderOf(place), UseAction.LiveView, node, local)] }] : [];

        if(Destination(node, view) is { } destination)
        {
            bound = [.. bound.Select(call => call.Starts.Contains(place) ? call.Retaining(destination) : call)];
        }

        return [.. bound, .. held, .. Finished(initializer, view)];
    }

    private static ImmutableArray<Call> Rebinding(RefRebindStatement node, BodyView view)
    {
        if(SourceBinding.Of(node) is not { Local: var local, Source: var source })
        {
            return [];
        }

        var value = Operand(source, view);
        var call = LenderOf(source, view) is { } lender
            ? RefusedAt(EscapingTask(source, lender, "alias"))
            : !local.IsReadonly && NamesOwnedLocation(value, source, view)
                ? RefusedAt(RowReason.OwnedLocationAliasedByRef, source, local, Named(node, new Place(local), view))
                : new Call { Uses = value.As == StandsAs.Copy ? Takes.Location(value, UseAction.LiveView, source, view, local) : [] };
        return Takes.After([value], call);
    }

    private static Call? Aliasing(LocalVariable local, Place place, Stands value, Expression initializer, BodyView view)
    {
        if(LenderOf(initializer, view) is { } lender)
        {
            return RefusedAt(EscapingTask(initializer, lender, "alias"), place);
        }

        if(!local.IsReadonly && NamesOwnedLocation(value, initializer, view))
        {
            return RefusedAt(RowReason.OwnedLocationAliasedByRef, initializer, local, place);
        }

        return LocalTiers.Applies(local, view.HolderOf(place), view.Clones, name => BoundFromLease(name, view))
            ? null
            : new Call { Uses = value.As == StandsAs.Copy ? Takes.Location(value, UseAction.LiveView, initializer, view, local) : [], Starts = [place] };
    }

    private static ImmutableArray<Call> Bound(LocalVariable local, Stands value, bool owned, Expression from, object at, BodyView view, IMistType? sourceType = null)
    {
        var place = Named(at, new Place(local), view);

        if(!view.IsOwnedValue(local.Type))
        {
            if(Located(local, view) && !value.Places.IsEmpty)
            {
                var tier = view.HolderOf(place);
                if(Lends(tier) is not null || (BodyTiers.Written(local) is null && LendingConvention.LocatedStruct(local.Type) && value.Places.Any(source => IsLeaseName(source, view))))
                {
                    return Takes.After([value], new Call { Uses = For(Takes.Location(value, LentAs(tier), from, view, local), local), Starts = [place] });
                }
            }

            return owned && local.Type is not ErrorType && !OwnedTypes.IsOwnedType(local.Type, view.Clones)
                ? [RefusedAt(new RowRefusal(RowReason.Shared, from, local, sourceType ?? HandedType(from, view), local.Type, ValueName: sourceType is null ? ReportOperand.Name(from) : null, ValueRole: sourceType is null ? null : "the enumerated value"), place)]
                : Takes.After([value], new Call { Uses = owned ? [] : Takes.By(value, UseAction.Read, from, view), Starts = [place] });
        }

        var limit = value.Leases.IsEmpty ? (Holder?)null : Holder.Borrowed;
        var holds = HoldsValue(local, place, view, value);
        if(holds && value.As == StandsAs.Places)
        {
            return Takes.After([value], Copying(value, from, CopyCalls.OfOperand(local.Type), from, view) with { Starts = [place] });
        }

        if(Lends(view.HolderOf(place)) is not { } grant || holds)
        {
            return Takes.After([value], new Call { Uses = MoveTo(value, from, view, "store", $"in '{local.Name}'"), Starts = [place], BindingTierLimit = limit });
        }

        var unowned = value.As != StandsAs.Nothing && (value.As != StandsAs.Places || value.Places.Any(lender => !IsHeldByAName(lender)));

        var reborrow = grant == UseAction.Borrow && at is LocalDeclarationStatement && !local.IsRef
            && from is LocalReferenceExpression { Local.IsRef: false } && value.Places.Length == 1;
        var role = reborrow ? UseRole.Reborrow : UseRole.Operand;
        return unowned && !HeldInPlace(local.Type)
            ? [RefusedAt(RowReason.LeaseOfUnownedValue, from, local, place)]
            : Takes.After([value], new Call { Uses = For(Takes.By(value, grant, from, view, local, role), local), Starts = [place], BindingTierLimit = limit });
    }

    private static ImmutableArray<Call> Deconstructing(TupleDeconstructionStatement node, FlowStep step, BodyView view)
    {
        var index = node.Targets.TakeWhile(target => !ReferenceEquals(target, step.Variable)).Count();

        if(index == node.Targets.Count)
        {
            return [];
        }

        var tuple = Operand(node.Initializer, view);
        var conversion = node.ElementConversions[index];
        var from = (Expression?)conversion ?? node.Initializer;
        var read = conversion is null ? Field(node, tuple with { First = [] }, [index], node.Targets[index].Type, view) : Operand(conversion.Operand, view);
        var value = conversion is null ? read : Operand(conversion, view);
        var moves = HandsOwned(tuple, node.Initializer, view) && tuple.Leases.IsEmpty && !tuple.Places.Any(place => Lends(view.HolderOf(place)) is not null);
        var calls = new List<Call>();

        if(index == 0)
        {
            calls.AddRange(tuple.First);
            calls.AddRange(node.ElementConversions.OfType<ImplicitConversionExpression>().SelectMany(converted => Of(new FlowStep(FlowStepKind.Evaluate, converted), view)));

            if(moves && !(tuple.As == StandsAs.Places && Enumerable.Range(0, node.Targets.Count).Any(position => SharedTarget(node, position, view) is not null)))
            {
                calls.Add(new Call { Uses = MoveTo(tuple, node.Initializer, view, "store", "in the deconstructed bindings") });
            }
        }

        if(SharedTarget(node, index, view) is { } shared)
        {
            calls.Add(RefusedAt(shared, Named(node, new Place(node.Targets[index]), view)));
        }
        else if(moves && !value.Places.IsEmpty && value.Places.All(place => tuple.Places.Any(held => held.IsAncestorOf(place))))
        {
            calls.Add(new Call { Starts = [Named(node, new Place(node.Targets[index]), view)] });
        }
        else
        {
            if(!moves && tuple.As != StandsAs.Copy && read is { As: StandsAs.Copy, Places.IsEmpty: false })
            {
                calls.Add(new Call { Uses = Takes.Location(read, UseAction.Read, from, view) });
            }

            calls.AddRange(Bound(node.Targets[index], value, conversion is null ? value.As == StandsAs.Places : HandsOwned(value, conversion, view), from, node, view));
        }

        return index == node.Targets.Count - 1 ? [.. calls, .. Finished(node, view)] : [.. calls];
    }

    // A target is typed by its own declaration, so what it is handed is asked of the tuple's type at its position, and of
    // each tuple a selecting initializer may yield, as <see cref="HandedType"/> reads one; a conversion the binder wrote
    // there is judged by its own row. A refused target leaves a named tuple unmoved, because the refusal changes no state
    // of its source (ownership-v3 Requirement 2.4).
    private static RowRefusal? SharedTarget(TupleDeconstructionStatement node, int index, BodyView view)
    {
        var target = node.Targets[index];

        if(node.ElementConversions[index] is not null || target.Type is ErrorType || OwnedTypes.IsOwnedType(target.Type, view.Clones))
        {
            return null;
        }

        foreach(var yielded in Operands.Selected(node.Initializer).Append(node.Initializer))
        {
            if(yielded.Type is ITupleType source && index < source.ElementTypes.Count && view.IsOwnedValue(source.ElementTypes[index]))
            {
                var element = yielded is TupleLiteralExpression literal && index < literal.Elements.Count ? literal.Elements[index] : null;

                return new RowRefusal(
                    RowReason.Shared, element ?? yielded, target, source.ElementTypes[index], target.Type,
                    ValueName: element is null ? null : ReportOperand.Name(element), ValueRole: element is null ? "an element of the deconstructed tuple" : null);
            }
        }

        return null;
    }

    private static ImmutableArray<Call> Returning(ReturnStatement node, BodyView view)
    {
        return node.Value is { } returned
            ? [.. Returned(returned, new BodyResult(node.TargetType, node.IsRef), view), .. Finished(returned, view), .. Failing(node, view)]
            : Failing(node, view);
    }

    private static ImmutableArray<Call> Returned(Expression returned, BodyResult result, BodyView view)
    {
        var value = Operand(returned, view);
        var owned = HandsOwned(value, returned, view);
        var whole = view.ReturnsWholeLoan && view.ReturnedLoan is not null;
        var call = whole ? new Call { Uses = Takes.By(value, UseAction.Borrow, returned, view) }
            : result.IsRef && LenderOf(returned, view) is { } lender ? RefusedAt(EscapingTask(returned, lender, "return"))
            : result.IsRef && NamesOwnedLocation(value, returned, view) ? RefusedAt(RowReason.OwnedLocationAliasedByRef, returned, result.Type)
            : owned && result.Type is { } target and not ErrorType && !OwnedTypes.IsOwnedType(target, view.Clones) ? RefusedAt(Sharing(returned, target, target, view))
            : new Call { Uses = result.IsRef ? [] : MoveTo(value, returned, view, "return", "from this member") };

        if(view.ReturnedLoan is { } promised)
        {
            if(value.Places is not [var holder] || (whole && (returned is not LocalReferenceExpression { Local.IsRef: false }
                || view.HolderOf(holder) != Holder.Borrowed || value.As != StandsAs.Places)))
            {
                return [RetainedRefusal(returned, "the return must identify a loan of the declared input")];
            }

            call = call with { Storage = new RequireLoan(holder, new Place(promised), returned, whole ? LoanKind.Whole : LoanKind.Retained) };
        }

        return Takes.After([value], call);
    }

    private static ImmutableArray<Call> Failing(ReturnStatement node, BodyView view)
    {
        if(view.Taker(node) is not ResultPropagationExpression propagation)
        {
            return [];
        }

        object full = propagation;

        while(view.Taker(full) is { } taker and not (Statement or LambdaExpression or AsyncBlockExpression))
        {
            full = taker;
        }

        return view.Taker(full) is LocalDeclarationStatement or TupleDeconstructionStatement or ReturnStatement or ForEachStatement or WithBlockStatement
            ? Finished(full, view)
            : [];
    }

    private static ImmutableArray<Call> Iterating(ForEachStatement node, FlowStep step, BodyView view)
    {
        var calls = new IterationCalls(node);
        if(step.Kind == FlowStepKind.Run)
        {
            return OwnedTypes.ArrayRead(node.Collection.Type, view.Clones) switch
            {
                StoredRead.Lease => [RetainedRefusal(node.Collection, "enumerating would export an element lease")],
                StoredRead.Move => [RefusedAt(RowReason.ArrayElementAccess, node.Collection, node.Collection.Type)],
                _ when calls.Open is { } made => CallOf(made, view.Signatures.Of(made), ReceiverOf(node.Collection, view), [], node, view, new CallResult(node, made.ReturnType)),
                _ => [],
            };
        }

        if(step.Kind != FlowStepKind.Introduce)
        {
            return [];
        }

        var walker = calls.Open?.ReturnType;
        var enumerator = new CallReceiver(walker is not null && view.IsOwnedValue(walker) ? Stands.Temporary(node) : Stands.Copy, node, walker);
        var conversion = node.ElementConversion;
        var yielded = calls.Current?.Type ?? conversion?.Operand.Type ?? node.Variable.Type;
        var item = conversion is null && view.IsOwnedValue(yielded) ? Stands.Temporary(node.Body) : Stands.Copy;
        var value = conversion is null ? item : Operand(conversion, view);

        return
        [
            .. calls.Advance is { } next ? CallOf(next, view.Signatures.Of(next), enumerator, [], node, view) : [],
            .. calls.Current is { } current
                ? CallOf(current, view.Signatures.OfGetter(current), enumerator, [], node, view, new CallResult((object?)conversion?.Operand ?? node.Body, yielded))
                : [],
            .. conversion is null ? [] : Of(new FlowStep(FlowStepKind.Evaluate, conversion), view),
            .. Bound(node.Variable, value, conversion is null ? item.As == StandsAs.Temporary : HandsOwned(value, conversion, view), conversion ?? node.Collection, node, view, conversion is null ? yielded : null),
            .. conversion is null ? Dropped(item, yielded, node, view) : Finished(conversion, view),
        ];
    }
}