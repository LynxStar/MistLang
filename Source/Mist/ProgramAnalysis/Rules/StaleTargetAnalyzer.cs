using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// An assignment finds its location before it evaluates its value (ownership-v3 Requirement 8.5 keeps <c>=</c> target
/// first), so a value that replaces an owned value the target is reached through leaves the store going into an ended
/// object (<see cref="ExchangeDecision.Stale"/>). What the value writes is read from the value itself and from each callee's
/// declared field uses, never by walking into a callee's callees, as no rule walks a call graph: a receiver has the fields its member
/// writes replaced, or only what lies below one its member's own body never stores whole, an extension receiver taken at
/// borrowed is an object borrow, an argument lent by location may be replaced whole, an object borrow may have anything
/// below it replaced, and a local function writes what its own body writes. This analyzer also reports the endings the
/// backend cannot yet perform (<see cref="EndedValues"/>).
/// </summary>
internal sealed class StaleTargetAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var tiers = new ThisTiers();

        foreach(var root in context.Bodies)
        {
            var referents = BodyWalker.DescendantsAndSelf(root.Root).OfType<LocalDeclarationStatement>()
                .Where(declaration => declaration.Local is { IsRef: true, Parameter: null } && declaration.Initializer is not null)
                .DistinctBy(declaration => declaration.Local)
                .ToDictionary(declaration => declaration.Local, declaration => declaration.Initializer!);
            Expression? referent(LocalVariable local)
            {
                return referents.GetValueOrDefault(local);
            }

            var parents = OwnershipAnalyzer.Parents(root.Root);
            Dictionary<Expression, OwningUse>? owning = null;
            IReadOnlyDictionary<Expression, OwningUse> moves()
            {
                return owning ??= OwningUses.Of(root.Root, LocalOwnership.For(root.Root), tiers, context.Model.Clones, HandOuts.Kept(root.Root, context))
                    .Where(use => use.Kind is not (UseKind.Argument or UseKind.Receiver)).DistinctBy(use => use.Value, ReferenceEqualityComparer.Instance)
                    .ToDictionary<OwningUse, Expression>(use => use.Value, ReferenceEqualityComparer.Instance);
            }

            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                switch(node)
                {
                    case AssignmentExpression assignment when Exchanges.TakeOf(assignment) is null:
                        var writes = Writes(assignment.Value, tiers, [], moves());
                        foreach(var (target, _) in Deconstructions.Pairs(assignment))
                        {
                            Judge(context, assignment, target, assignment.IsCoalescing ? [.. writes.Where(write => write.Ends)] : writes, referent);
                        }

                        if(assignment.IsCoalescing)
                        {
                            break;
                        }

                        if(EndedValues.EndsProperty(assignment, root.Member) && !(parents.TryGetValue(assignment, out var statement) && statement is ExpressionStatement))
                        {
                            context.Report(
                                ProgramAnalysisDiagnostics.EndingUnsupported, assignment.Node, [assignment],
                                new NameValue(OwnershipFlow.Spelled(assignment.Target) ?? "the property"), new EnumValue("a property's old value is ended only by an assignment that is a statement of its own"));
                        }

                        if(EndedValues.UnendableSetterStore(assignment) is { } property)
                        {
                            context.Report(
                                ProgramAnalysisDiagnostics.EndingUnsupported, assignment.Node, [assignment],
                                new NameValue(property.Name), new EnumValue("a setter cannot tell a struct property's first store from an overwrite"));
                        }

                        break;

                    case CompoundAssignmentExpression compound:
                        Judge(context, compound, compound.Target, Writes(compound.Value, tiers, [], moves()), referent);
                        break;

                    case ReplaceExpression replace when EndedValues.Unowned(replace, parents) && !EndedValues.EndsInPlace(replace, parents) && InIterator(replace, parents):
                        context.Report(
                            ProgramAnalysisDiagnostics.EndingUnsupported, replace.Node, [replace],
                            new NameValue(OwnershipFlow.Spelled(replace.Slot) ?? "the slot"), new EnumValue("its unused result is used inside a for-loop iterator"));
                        break;
                }
            }

            if(root.Member is Constructor constructor && ReferenceEquals(root.Root, constructor.Body))
            {
                foreach(var (store, name) in EndedValues.Unendable(constructor))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.EndingUnsupported, store.Node, [store], new NameValue(name),
                        new EnumValue("the constructor may or may not have stored it before this point"));
                }
            }
        }
    }

    private static void Judge(AnalysisContext context, Expression assignment, Expression target, IReadOnlyList<WrittenPath> writes, Func<LocalVariable, Expression?> referent)
    {
        if(writes.Count > 0 && ExchangeDecision.Stale(target, writes, referent) is var (read, writer))
        {
            context.Report(
                ProgramAnalysisDiagnostics.StaleTarget, assignment.Node, [assignment],
                new NameValue(OwnershipFlow.Spelled(target) ?? "the target"), new NameValue(OwnershipFlow.Spelled(read) ?? "its holder"), new EnumValue(writer));
        }
    }

    private static List<WrittenPath> Writes(object value, ThisTiers tiers, HashSet<Method> entered, IReadOnlyDictionary<Expression, OwningUse> moves)
    {
        var writes = new List<WrittenPath>();

        foreach(var node in BodyWalker.DescendantsAndSelf(value))
        {
            if(node is Expression taken && !ReferenceEquals(taken, value) && moves.TryGetValue(taken, out var use))
            {
                writes.AddRange(MovedLocals(taken).Select(moved => new WrittenPath(moved, null, Inclusive: true, $"the move into {use.Destination}", Ends: true)));
            }

            foreach(var written in Exchanges.Written(node))
            {
                writes.Add(new WrittenPath(written, null, Inclusive: true, "the exchange"));
            }

            switch(node)
            {
                case AssignmentExpression assignment:
                    writes.AddRange(Deconstructions.Pairs(assignment).Select(pair => new WrittenPath(pair.Target, null, Inclusive: true, "an assignment")));
                    writes.AddRange(Setter(assignment.Target, tiers));
                    break;

                case CompoundAssignmentExpression compound:
                    writes.Add(new WrittenPath(compound.Target, null, Inclusive: true, "an assignment"));
                    break;

                case InvocationExpression invocation when LocalFunctionReads.Entered(invocation) is { Body: { } body } function:
                    if(entered.Add(function))
                    {
                        writes.AddRange(Writes(body, tiers, entered, moves).Select(write => write with { Writer = $"'{function.Name}'" }));
                    }

                    break;

                case InvocationExpression { Method: { Modifiers.IsStatic: false, Body: not null } callee } invocation when ThisTiers.ExtensionReceiver(callee) is not null:
                    if(ThisTiers.ReceiverOf(invocation) is { } extended && tiers.Required(callee) >= ThisTier.Borrowed)
                    {
                        writes.Add(new WrittenPath(extended, null, Inclusive: tiers.Required(callee) == ThisTier.Owned, $"'{callee.Name}'"));
                    }

                    break;

                case InvocationExpression { Method: { Modifiers.IsStatic: false, DeclaringType: not null, Body: not null } callee } invocation:
                    var receiver = ThisTiers.ReceiverOf(invocation);
                    if(Consumers.Receiver(invocation, tiers, OwnedSlots.Clones) is not null)
                    {
                        writes.Add(new WrittenPath(receiver, null, Inclusive: true, $"'{callee.Name}'", Ends: true));
                    }
                    else
                    {
                        writes.AddRange(tiers.FieldUses(callee).Where(use => use.Value.HasFlag(FieldUse.Writes))
                            .Select(use => new WrittenPath(receiver, use.Key, Inclusive: Replaces(callee, use.Key, tiers), $"'{callee.Name}'")));
                    }

                    break;
            }

            foreach(var pair in CallArguments.Of(node, OwnedSlots.Clones) ?? [])
            {
                if(pair.Taken is { IsRef: true, IsReadonly: false })
                {
                    writes.Add(new WrittenPath(pair.Argument, null, Inclusive: true, $"the call that takes '{pair.Parameter.Name}'"));
                }
                else if(pair.Taken.Ownership is OwnershipKind.Owned)
                {
                    writes.AddRange(MovedLocals(pair.Argument).Select(moved => new WrittenPath(moved, null, Inclusive: true, $"the call that takes '{pair.Parameter.Name}'", Ends: true)));
                }
                else if(pair.Taken is { IsRef: false, Ownership: OwnershipKind.Borrowed })
                {
                    writes.Add(new WrittenPath(pair.Argument, null, Inclusive: false, $"the call that borrows '{pair.Parameter.Name}'"));
                }
            }
        }

        return writes;
    }

    private static IEnumerable<Expression> MovedLocals(Expression value)
    {
        return OwnershipAnalyzer.Selected(value).Select(OwnershipAnalyzer.Unwrapped).SelectMany(leaf => leaf switch
        {
            CloneExpression clone when LocalOwnership.IsElided(clone) => MovedLocals(clone.Source),
            LocalReferenceExpression => [leaf],
            _ => [],
        });
    }

    private static IEnumerable<WrittenPath> Setter(Expression target, ThisTiers tiers)
    {
        var (receiver, property) = target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: var found }, Receiver: var holder } => (holder, found),
            PropertyReferenceExpression { Property: var found } => (null, found),
            _ => (null, null),
        };

        return property is null ? []
            : tiers.SetterUses(property).Where(use => use.Value.HasFlag(FieldUse.Writes))
                .Select(use => new WrittenPath(receiver, use.Key, Inclusive: true, $"the setter of '{property.Name}'"));
    }

    internal static bool Replaces(Method callee, Field field, ThisTiers tiers)
    {
        foreach(var node in BodyWalker.DescendantsAndSelf(callee.Body!))
        {
            IEnumerable<Expression> stored = node switch
            {
                AssignmentExpression assignment => [.. Deconstructions.Pairs(assignment).Select(pair => pair.Target), .. Exchanges.Written(node)],
                CompoundAssignmentExpression compound => [compound.Target],
                LocalDeclarationStatement { Local.IsRef: true, Initializer: { } bound } => [bound],
                _ => Exchanges.Written(node),
            };

            if(stored.Any(target => EndedValues.Names(OwnershipAnalyzer.Unwrapped(target), field))
                || (node is LocalDeclarationStatement { Initializer: { } initializer } && OwnershipAnalyzer.Unwrapped(initializer) is ThisExpression)
                || (node is AssignmentExpression { Target: var set } && Set(set) is { } property && Stores(tiers.SetterUses(property), field))
                || (node is InvocationExpression { Method: { Modifiers.IsStatic: false } nested } invocation && (ThisTiers.ReceiverOf(invocation) is not { } on || ThisTiers.IsReceiver(on, null))
                    && (nested.Body is null || !ThisTiers.Summarized(nested, callee.DeclaringType) || Stores(tiers.FieldUses(nested), field)))
                || (CallArguments.Of(node, OwnedSlots.Clones) ?? []).Any(pair => OwnershipAnalyzer.Unwrapped(pair.Argument) is var argument
                    && ((argument is ThisExpression && (pair.Taken.IsRef || pair.Taken.Ownership is OwnershipKind.Owned or OwnershipKind.Borrowed))
                        || (EndedValues.Names(argument, field) && (pair.Taken is { IsRef: true, IsReadonly: false } || pair.Taken.Ownership is OwnershipKind.Owned)))))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Stores(IReadOnlyDictionary<Field, FieldUse> uses, Field field)
    {
        return uses.TryGetValue(field, out var use) && use.HasFlag(FieldUse.Replaces);
    }

    private static Property? Set(Expression target)
    {
        return target switch
        {
            MemberAccessExpression { Receiver: var holder, Member: PropertyResult { Property: var property } } when ThisTiers.IsReceiver(holder, null) => property,
            PropertyReferenceExpression { Property: var property } => property,
            _ => null,
        };
    }

    private static bool InIterator(Expression replace, IReadOnlyDictionary<object, object> parents)
    {
        object current = replace;

        while(parents.TryGetValue(current, out var parent))
        {
            if(parent is ForStatement loop)
            {
                return ReferenceEquals(loop.Iterator, current);
            }

            if(parent is Statement)
            {
                return false;
            }

            current = parent;
        }

        return false;
    }
}