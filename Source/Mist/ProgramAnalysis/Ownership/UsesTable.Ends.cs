using System.Collections.Immutable;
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
/// made as the owner's use whatever Tier the name has, because the scope ends the value and not the name: a
/// <c>borrowed</c> name of a struct uses its own copy at <c>borrowed</c>, and only its scope can end that copy
/// (Requirement 7.1).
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
            (FlowStepKind.End, IfStatement test) => [.. Names(Within(test.Condition), view)],
            (FlowStepKind.End, WhileStatement loop) => [.. Names(Within(loop.Condition), view)],
            (FlowStepKind.End, ForStatement loop) => loop.Condition is null ? [] : [.. Names(Within(loop.Condition), view)],
            (FlowStepKind.End, ForEachStatement loop) =>
            [
                .. loop.GetEnumerator?.ReturnType is { } walker && view.IsOwnedValue(walker) ? Dropped(Stands.Temporary(loop), walker, loop, view) : [],
                .. Finished(loop.Collection, view),
            ],
            (FlowStepKind.End, SwitchArm arm) => [.. Names([.. arm.Guard is null ? [] : Within(arm.Guard), .. Within(arm.Pattern)], view, Operand(arm, view).Places)],
            (FlowStepKind.End, Expression full) => view.Taker(full) switch
            {
                IfStatement or WhileStatement => Finished(full, view, names: false),
                ForStatement loop when ReferenceEquals(loop.Condition, full) => Finished(full, view, names: false),
                SwitchArm arm when ReferenceEquals(arm.Guard, full) => Finished(full, view, names: false),
                _ => [.. Finished(full, view), .. ReferenceEquals(full, view.Body) ? Parameters(full, view) : []],
            },
            _ => throw Row.Missing(step.Node.GetType()),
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
            .Select(parameter => Closed(parameter, body, view, declaredHere: false));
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
        var owns = view.IsOwnedValue(name.Type) && (Lends(view.HolderOf(place)) is null || (declaredHere && HoldsItsCopy(name, place, view)));

        if(owns)
        {
            return Ending(place, name.Type, made, view) with { Releases = [name] };
        }

        return new Call { Releases = [name], Uses = TaskResult.Awaits(name.Type) ? DropReads(name.Type, made, view) : [] };
    }

    private static ImmutableArray<Call> Finished(object full, BodyView view, bool names = true)
    {
        var nodes = Within(full).ToList();
        var ended = new List<(Place Place, IMistType? Type)>();

        foreach(var node in nodes)
        {
            if(Operand(node, view) is not { As: StandsAs.Temporary } made)
            {
                continue;
            }

            foreach(var place in made.Places.Where(place => !ended.Exists(known => known.Place == place)))
            {
                ended.Add((place, (place.Root as Expression ?? node as Expression)?.Type));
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
        return new Call { Uses = [new Use(place, Holder.Owner, UseAction.End, made), .. DropReads(type, made, view)] };
    }

    private static ImmutableArray<Use> DropReads(IMistType? type, object at, BodyView view)
    {
        return [.. DropsOf(type).SelectMany(drop => ContextArguments(view.Signatures.Of(drop), at, view))];
    }

    private static IEnumerable<Method> DropsOf(IMistType? type)
    {
        if(type is null)
        {
            return [];
        }

        var held = OwnedTypes.Unwrapped(type);

        if(UnionMembers.Of(held) is { } members)
        {
            return members.SelectMany(DropsOf);
        }

        if(held is ITupleType tuple)
        {
            return tuple.ElementTypes.SelectMany(DropsOf);
        }

        for(var current = Definition(held); current is not null; current = Definition(current.BaseType))
        {
            if((current.MethodsList.Find(method => method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false }) ?? current.SynthesizedDrop) is { } found)
            {
                return [found];
            }
        }

        return [];
    }

    private static IEnumerable<object> Within(object full)
    {
        var pending = new Stack<object>([full]);

        while(pending.TryPop(out var node))
        {
            yield return node;

            if(node is LambdaExpression or AsyncBlockExpression)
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