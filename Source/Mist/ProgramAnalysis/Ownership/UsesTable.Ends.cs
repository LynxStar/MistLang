using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What ends at an End or a Leave step (ownership-v3 design, "The steps the walk needs"). Every temporary of an
/// expression and every name of a scope gets its end, taken or not and bound on this path or not: the state table
/// lets an End stand where nothing is held, so which of them still hold a value is never decided here. An End is
/// made as the owner's use. Releasing a lease leaves its lender responsible for ending the value.
/// </summary>
internal static partial class UsesTable
{
    private static ImmutableArray<Call> Ends(FlowStep step, BodyView view)
    {
        return (step.Kind, step.Node) switch
        {
            (FlowStepKind.Leave, Block block) => Leaving(block, view),
            (FlowStepKind.Leave, ForStatement loop) => [.. Closing(DeclaredBy(loop.Initializer), loop, view)],
            (FlowStepKind.End, ExpressionStatement statement) => Finished(statement.Expression, view),
            (FlowStepKind.End, RefRebindStatement rebind) => Finished(rebind.Source, view),
            (FlowStepKind.End, IfStatement test) => [.. Names(Within(test.Condition), view)],
            (FlowStepKind.End, WhileStatement loop) => [.. Names(Within(loop.Condition), view)],
            (FlowStepKind.End, ForStatement loop) => loop.Condition is null ? [] : [.. Names(Within(loop.Condition), view)],
            (FlowStepKind.End, ForEachStatement loop) =>
            [
                .. new IterationCalls(loop).Open?.ReturnType is { } walker && view.IsOwnedValue(walker) ? Dropped(Stands.Temporary(loop), walker, loop, view) : [],
                .. Finished(loop.Collection, view),
            ],
            (FlowStepKind.End, SwitchArm arm) => EndingArm(new ArmTransfer(arm, step.Holds ? step.SelectionTarget : null), view),
            (FlowStepKind.EndSelection, SwitchExpression choice) => SwitchFieldOwner(choice, view) is { } owner
                ? [Ending(new Place(owner), owner.Type, owner, view)] : [],
            (FlowStepKind.End, Expression full) => view.Taker(full) switch
            {
                IfStatement or WhileStatement => Finished(full, view, names: false),
                ForStatement loop when ReferenceEquals(loop.Condition, full) => Finished(full, view, names: false),
                SwitchArm arm when ReferenceEquals(arm.Guard, full) => Finished(full, view, names: false),
                _ when ReferenceEquals(full, view.Body) => [.. view.Returns is { } result ? Returned(full, result, view) : [], .. Finished(full, view), .. Parameters(full, view)],
                var taker => taker is null ? Rooted(full, view) : Finished(full, view),
            },
            _ => throw Row.Missing(step.Node.GetType()),
        };
    }

    private static bool ResultIsUsed(Expression full, BodyView view)
    {
        return view.Taker(full) switch
        {
            ExpressionStatement => false,
            ForStatement loop when ReferenceEquals(full, loop.Iterator) => false,
            null when ReferenceEquals(full, view.Body) => view.Returns is not null,
            null => view.Initializes is not null || view.Body is not null,
            _ => true,
        };
    }

    private static ImmutableArray<Call> Leaving(Block block, BodyView view)
    {
        var scoped = view.Taker(block);
        var declared = block.Statements.SelectMany(DeclaredBy);

        return
        [
            new Call { Releases = [block] },
            .. Closing(scoped is ForEachStatement loop ? declared.Prepend(loop.Variable) : declared, block, view),
            .. ReferenceEquals(block, view.Body) ? Parameters(block, view) : [],
            .. scoped is WithBlockStatement installation ? WithExit(installation, view) : [],
        ];
    }

    private static IEnumerable<LocalVariable> DeclaredBy(Statement? statement)
    {
        return statement switch
        {
            LocalDeclarationStatement declaration => [declaration.Local],
            TupleDeconstructionStatement deconstruction => deconstruction.Targets,
            _ => [],
        };
    }

    private static IEnumerable<Call> Closing(IEnumerable<LocalVariable> declared, object at, BodyView view)
    {
        return declared.Reverse().Select(name => Closed(name, at, view, declaredHere: true));
    }

    private static IEnumerable<Call> Parameters(object body, BodyView view)
    {
        return view.Parameters.Reverse()
            .Where(parameter => view.IsOwnedValue(parameter.Type) && view.TierOf(parameter) == Holder.Owner)
            .Select(parameter => Closed(parameter, body, view, declaredHere: false))
            .Concat(view.Receiver is var (receiver, type) ? [Ending(new Place(receiver), type, body, view)] : []);
    }

    private static IEnumerable<Call> Names(IEnumerable<object> nodes, BodyView view, ImmutableArray<Place> handedOn = default)
    {
        return nodes.OfType<Pattern>()
            .Where(pattern => pattern.Binding is { } name && (handedOn.IsDefault || !handedOn.Contains(Named(pattern, new Place(name), view))))
            .Select(pattern => Closed(pattern.Binding!, pattern, view, declaredHere: false));
    }

    private static Call Closed(LocalVariable name, object at, BodyView view, bool declaredHere)
    {
        var place = Named(at, new Place(name), view);
        var made = view.DeclarationOf(name) ?? name;
        var owns = view.IsOwnedValue(name.Type) && (Lends(view.HolderOf(place)) is null || (declaredHere && HoldsValue(name, place, view)));

        if(owns)
        {
            return Ending(place, name.Type, made, view) with { Releases = [name] };
        }

        return new Call { Releases = [name], Uses = TaskResult.Awaits(name.Type) ? DropReads(name.Type, made, view) : [] };
    }

    private static ImmutableArray<Call> EndingArm(ArmTransfer transfer, BodyView view)
    {
        var chosen = Chosen(transfer, view);
        var surviving = Surviving(transfer.Arm, chosen, view);
        var names = Names(transfer.Tests.Reverse().SelectMany(Within), view, surviving.Places);
        if(transfer.Choice is not { } choice || SwitchFieldOwner(choice, view) is not { } owner)
        {
            return [.. names];
        }

        // A location yielded by the arm remains leased by the result when the switch ends its owner.
        var places = chosen.As == StandsAs.Places ? chosen.Places.Where(place => ReferenceEquals(place.Root, owner)) : [];
        return [.. names, .. Made([.. places.Select(place => new Use(place, Holder.Owner, UseAction.Borrow, transfer.Result.Value, Until: choice))])];
    }

    private static ImmutableArray<Call> Finished(object full, BodyView view, bool names = true, ImmutableArray<Place> taken = default)
    {
        var nodes = Within(full).ToList();
        var held = nodes.OfType<SwitchExpression>().Select(choice => SwitchFieldOwner(choice, view)).OfType<Expression>()
            .ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var ended = new List<(Place Place, IMistType? Type)>();

        foreach(var node in nodes)
        {
            if(Operand(node, view) is not { As: StandsAs.Temporary } made)
            {
                continue;
            }

            foreach(var place in made.Places.Where(place => !held.Contains(place.Root) && !ended.Exists(known => known.Place == place)
                && (taken.IsDefault || !taken.Contains(place))))
            {
                ended.Add((place, Yields(place.Root) ?? Yields(node)));
            }
        }

        return [.. ended.Select(temporary => Ending(temporary.Place, temporary.Type, temporary.Place.Root, view)), .. names ? Names(nodes, view) : []];
    }

    private static ImmutableArray<Call> Dropped(Stands temporary, IMistType? type, object made, BodyView view)
    {
        return [.. temporary.Places.Select(place => Ending(place, type, made, view))];
    }

    private static Call Ending(Place place, IMistType? type, object made, BodyView view)
    {
        return new Call { Uses = [new Use(place, Holder.Owner, UseAction.End, made), .. DropReads(type, made, view, [place])] };
    }

    private static ImmutableArray<Use> DropReads(IMistType? type, object at, BodyView view, ImmutableArray<Place> targets = default)
    {
        var drops = type is null ? [] : Drops(type, view).OfType<Method>().ToList();

        return
        [
            .. ContextArguments(ReadTogether(drops.Select(view.Signatures.Of)), at, view).Select(use => use with
            {
                For = use.For is ReadThrough read ? read with { Member = DropReading(drops, read.Context, view) } : use.For,
                DropTargets = targets.IsDefault ? [] : targets,
            }),
        ];
    }

    private static Method? DropReading(List<Method> drops, IMistType context, BodyView view)
    {
        var reading = drops.Where(drop => view.Signatures.Of(drop).Reads.Any(read => ContextKeys.Same(read.Type, context))).ToList();

        return reading.Find(drop => view.Signatures.Of(drop).Reads.Any(read => ContextKeys.Same(read.Type, context) && read.Tier == Holder.Borrowed)) ?? reading.FirstOrDefault();
    }

    private static IMistType? Yields(object root)
    {
        return root switch
        {
            Expression expression => expression.Type,
            LocalVariable name => name.Type,
            PropertySubpattern read => read.MemberType,
            ListPatternElement item => item.ScrutineeType ?? item.Subpattern?.NarrowedType,
            _ => null,
        };
    }

    private static CallResult? ResultAt(object root)
    {
        return Yields(root) is { } type ? new CallResult(root, type) : null;
    }

    private static IEnumerable<object> Within(object full)
    {
        return Graphed(full, intoLifts: false);
    }

    private static IEnumerable<object> Graphed(object full, bool intoLifts)
    {
        var pending = new Stack<object>([full]);

        while(pending.TryPop(out var node))
        {
            yield return node;

            if(node is LambdaExpression or AsyncBlockExpression || (!intoLifts && node is AsyncExpression { IsLift: true }))
            {
                continue;
            }

            foreach(var child in node is TypeTestPattern { Refinement: { } refinement } ? [refinement] : BodyWalker.ChildrenOf(node))
            {
                pending.Push(child);
            }
        }
    }
}