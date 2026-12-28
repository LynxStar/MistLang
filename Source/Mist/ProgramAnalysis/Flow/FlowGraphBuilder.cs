using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Branches expose bindings only on matching paths; literal conditions have only their reachable exit,
/// so breaks from an unconditional loop count. A struct-field target writes storage without reading
/// its local receiver; a class-field target dereferences and reads its receiver.
/// </summary>
internal sealed partial class FlowGraphBuilder
{
    private readonly List<FlowBlock> blocks = [];
    private readonly Dictionary<object, FlowGraph> nested = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SyntaxNode, FlowSite> syntaxSites = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalFunctionStatement, FlowSite> localFunctionSites = new(ReferenceEqualityComparer.Instance);
    private readonly List<FlowLoop> loops = [];
    private readonly HashSet<SwitchArm> fallibleGuards = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<(FlowBlock Exit, int Depth)> breakTargets = new();
    private readonly Stack<FlowStep> scopes = new();
    private readonly FlowBlock exit;

    private readonly Func<object, object?, IReadOnlyList<LocalVariable>, FlowGraph> nestedBuilder;

    private FlowGraphBuilder(Func<object, object?, IReadOnlyList<LocalVariable>, FlowGraph>? nestedBuilder)
    {
        this.nestedBuilder = nestedBuilder ?? ((root, introducer, introduced) => Build(root, introducer, introduced, null));
        exit = NewBlock();
    }

    public static FlowGraph Build(object root)
    {
        return Build(root, introducer: null, [], null);
    }

    internal static FlowGraph Build(object root, object? introducer, IReadOnlyList<LocalVariable> introduced, Func<object, object?, IReadOnlyList<LocalVariable>, FlowGraph>? nestedBuilder)
    {
        var builder = new FlowGraphBuilder(nestedBuilder);
        var entry = builder.NewBlock();

        foreach(var variable in introduced)
        {
            entry.Steps.Add(new FlowStep(FlowStepKind.Introduce, introducer!, variable));
        }

        var end = root switch
        {
            Statement statement => builder.Statement(statement, entry),
            Expression expression => builder.Scoped(expression, expression, entry),
            _ => throw new InvalidOperationException($"ICE: no flow can be built over a {root.GetType().Name} root."),
        };

        end.Successors.Add(builder.exit);

        return new FlowGraph(entry, builder.exit, builder.blocks, builder.loops, builder.nested, builder.syntaxSites, builder.localFunctionSites) { FallibleGuards = builder.fallibleGuards };
    }

    private FlowBlock Statement(Statement statement, FlowBlock current, FlowSite? preceding = null)
    {
        switch(statement)
        {
            case Block block:
                scopes.Push(new FlowStep(FlowStepKind.Leave, block));

                current = StatementList(block, current);
                current.Steps.Add(scopes.Pop());
                return current;

            case ExpressionStatement expressionStatement:
                return Scoped(expressionStatement, expressionStatement.Expression, current);

            case RefRebindStatement rebind:
                RecordSite(rebind.Node, current);
                scopes.Push(End(rebind));
                current = Expression(rebind.Source, current);
                current.Steps.Add(Evaluate(rebind));
                current.Steps.Add(scopes.Pop());
                return current;

            case LocalDeclarationStatement declaration:
                RecordSite(declaration.Local.DeclarationNode, current);
                current = Captured(declaration, current);

                if(declaration.Initializer is { } initializer)
                {
                    current = Expression(initializer, current);
                }

                current.Steps.Add(new FlowStep(FlowStepKind.Declare, declaration, declaration.Local));
                return current;

            case TupleDeconstructionStatement deconstruction:
                foreach(var target in deconstruction.Targets)
                {
                    RecordSite(target.DeclarationNode, current);
                }

                current = Captured(deconstruction, current);
                current = Expression(deconstruction.Initializer, current);

                foreach(var target in deconstruction.Targets)
                {
                    current.Steps.Add(new FlowStep(FlowStepKind.Introduce, deconstruction, target));
                }

                return current;

            case ReturnStatement returnStatement:
                if(returnStatement.Value is { } value)
                {
                    current = Expression(value, current);
                }

                current.Steps.Add(Evaluate(returnStatement));
                Leave(current, depth: 0);
                current.Successors.Add(exit);
                return NewBlock();

            case BreakStatement breakStatement:
                current.Steps.Add(Evaluate(breakStatement));
                Leave(current, breakTargets.Count > 0 ? breakTargets.Peek().Depth : 0);
                current.Successors.Add(breakTargets.Count > 0 ? breakTargets.Peek().Exit : exit);
                return NewBlock();

            case IfStatement ifStatement:
                {
                    scopes.Push(End(ifStatement));
                    var (then, otherwise) = Tested(ifStatement.Condition, current);
                    otherwise.Steps.Add(End(ifStatement) with { Holds = false });
                    then = Statement(ifStatement.ThenBranch, then);
                    then.Steps.Add(scopes.Pop());

                    if(ifStatement.ElseBranch is { } elseBranch)
                    {
                        scopes.Push(End(ifStatement));
                        otherwise = Statement(elseBranch, otherwise);
                        otherwise.Steps.Add(scopes.Pop());
                    }

                    return Join(then, otherwise);
                }

            case WhileStatement whileStatement:
                return Loop(current, whileStatement, header => Tested(whileStatement.Condition, header), whileStatement.Body, iterator: null);

            case ForStatement forStatement:
                {
                    var scoped = forStatement.Initializer is LocalDeclarationStatement;

                    if(scoped)
                    {
                        scopes.Push(new FlowStep(FlowStepKind.Leave, forStatement));
                    }

                    if(forStatement.Initializer is { } forInitializer)
                    {
                        current = Statement(forInitializer, current);
                    }

                    var after = Loop(
                        current,
                        forStatement,
                        header => forStatement.Condition is { } condition ? Tested(condition, header) : (header, NewBlock()),
                        forStatement.Body,
                        forStatement.Iterator);

                    if(scoped)
                    {
                        after.Steps.Add(scopes.Pop());
                    }

                    return after;
                }

            case ForEachStatement forEach:
                RecordSite(forEach.Variable.DeclarationNode, current);
                current = Captured(forEach, current);
                current = Expression(forEach.Collection, current);
                current.Steps.Add(Run(forEach));

                return Loop(
                    current,
                    forEach,
                    header =>
                    {
                        var body = Successor(header);
                        body.Steps.Add(new FlowStep(FlowStepKind.Introduce, forEach, forEach.Variable));
                        return (body, Successor(header));
                    },
                    forEach.Body,
                    iterator: null);

            case WithBlockStatement withBlock:
                RecordSite(withBlock.DeclarationNode, current);
                current = Captured(withBlock, current);
                current = Expression(withBlock.Value, current);
                current.Steps.Add(Run(withBlock));

                if(withBlock.Binding is { } binding)
                {
                    current.Steps.Add(new FlowStep(FlowStepKind.Introduce, withBlock, binding));
                }

                return Statement(withBlock.Body, current);

            case LocalFunctionStatement function:
                RecordLocalFunction(function, current, preceding);
                nested[function] = nestedBuilder(function.Body, function, function.Parameters);
                current.Steps.Add(Evaluate(function));
                return current;

            case UnsupportedStatement unsupported:
                current.Steps.Add(Evaluate(unsupported));
                return current;

            default:
                throw new InvalidOperationException($"ICE: FlowGraphBuilder has no row for {statement.GetType().Name}.");
        }
    }

    private FlowBlock Loop(
        FlowBlock current,
        Statement loop,
        Func<FlowBlock, (FlowBlock Body, FlowBlock Exit)> head,
        Block body,
        Expression? iterator)
    {
        var header = Successor(current);
        var depth = scopes.Count;
        scopes.Push(End(loop));
        var (bodyEntry, conditionExit) = head(header);
        conditionExit.Steps.Add(End(loop));
        var after = Successor(conditionExit);

        breakTargets.Push((after, depth));
        var bodyEnd = Statement(body, bodyEntry);
        _ = breakTargets.Pop();

        if(iterator is { } step)
        {
            bodyEnd = Scoped(step, step, bodyEnd);
        }

        var round = scopes.Pop();

        if(loop is not ForEachStatement)
        {
            bodyEnd.Steps.Add(round);
        }

        bodyEnd.Successors.Add(header);
        loops.Add(new FlowLoop(header, bodyEnd, body));
        return after;
    }

    private FlowBlock Scoped(object scope, Expression expression, FlowBlock current)
    {
        scopes.Push(End(scope));
        current = Expression(expression, current);
        current.Steps.Add(scopes.Pop());
        return current;
    }

    private (FlowBlock WhenTrue, FlowBlock WhenFalse) Tested(Expression condition, FlowBlock current)
    {
        scopes.Push(End(condition));
        var (whenTrue, whenFalse) = Condition(condition, current);
        var ended = scopes.Pop();

        // A literal's other exit is a block no path enters, so its one End follows its Evaluate where the path still is.
        if(condition is LiteralExpression { Value: bool })
        {
            current.Steps.Add(ended);
        }
        else
        {
            whenTrue.Steps.Add(ended);
            whenFalse.Steps.Add(ended);
        }

        return (whenTrue, whenFalse);
    }

    private (FlowBlock WhenTrue, FlowBlock WhenFalse) Condition(Expression condition, FlowBlock current)
    {
        RecordSite(condition.Node, current);
        switch(condition)
        {
            case BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd } both:
                {
                    var (leftTrue, leftFalse) = Condition(both.Left, current);
                    var (rightTrue, rightFalse) = Condition(both.Right, leftTrue);
                    return Evaluated(both, rightTrue, Join(leftFalse, rightFalse));
                }

            case BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalOr } either:
                {
                    var (leftTrue, leftFalse) = Condition(either.Left, current);
                    var (rightTrue, rightFalse) = Condition(either.Right, leftFalse);
                    return Evaluated(either, Join(leftTrue, rightTrue), rightFalse);
                }

            case UnaryExpression { OperatorKind: UnaryOperatorKind.LogicalNot } negation:
                {
                    var (whenTrue, whenFalse) = Condition(negation.Operand, current);
                    return Evaluated(negation, whenFalse, whenTrue);
                }

            case IsPatternExpression test:
                {
                    current = Expression(test.Scrutinee, current);
                    current.Steps.Add(Run(test));
                    var (matched, unmatched) = Pattern(test.Pattern, current, new BindingInput(test.Scrutinee));
                    return Assumed(test, Evaluated(test, matched, unmatched));
                }

            case LiteralExpression { Value: bool constant }:
                current.Steps.Add(Evaluate(condition));
                return constant ? (Successor(current), NewBlock()) : (NewBlock(), Successor(current));

            default:
                current = Expression(condition, current);
                return Assumed(condition, (Successor(current), Successor(current)));
        }
    }

    private static (FlowBlock, FlowBlock) Evaluated(Expression node, FlowBlock whenTrue, FlowBlock whenFalse)
    {
        whenTrue.Steps.Add(Evaluate(node));
        whenFalse.Steps.Add(Evaluate(node) with { Holds = false });
        return (whenTrue, whenFalse);
    }

    private readonly record struct BindingInput(Expression? Source, IReadOnlyList<int>? Elements = null);

    private (FlowBlock Matched, FlowBlock Unmatched) Pattern(Pattern pattern, FlowBlock current, BindingInput input)
    {
        RecordSite(pattern.Node, current);
        switch(pattern)
        {
            case CatchAllPattern:
                return Bound(pattern, current, NewBlock(), input);

            case TypeTestPattern test:
                {
                    var (matched, unmatched) = Split(Captured(test, current));

                    if(test.Refinement is { } refinement)
                    {
                        var (refined, unrefined) = Pattern(refinement, matched, input);
                        matched = refined;
                        unmatched = Join(unmatched, unrefined);
                    }

                    return Bound(pattern, matched, unmatched, input);
                }

            case ComparisonPattern comparison:
                return Split(Expression(comparison.Bound, current));

            case RegexPattern:
                return Split(current);

            case NegatedPattern negated:
                {
                    var (matched, unmatched) = Pattern(negated.Operand, current, input);
                    return (unmatched, matched);
                }

            case ConjunctionPattern conjunction:
                return All(conjunction.Operands.Select(operand => ((object?)null, operand)), current, input);

            case DisjunctionPattern disjunction:
                {
                    var (matched, unmatched) = Pattern(disjunction.Operands[0], current, input);

                    foreach(var operand in disjunction.Operands.Skip(1))
                    {
                        var (also, neither) = Pattern(operand, unmatched, input);
                        matched = Join(matched, also);
                        unmatched = neither;
                    }

                    return (matched, unmatched);
                }

            case PropertyPattern property:
                {
                    var (matched, unmatched) = property.TypeTest is { } typeTest ? Pattern(typeTest, current, input) : Split(current);
                    var (all, some) = All(property.Subpatterns.Select(subpattern => ((object?)subpattern, subpattern.Pattern)), matched);
                    return Bound(pattern, all, Join(unmatched, some), input);
                }

            case TuplePattern tuple:
                {
                    var (matched, unmatched) = tuple.TestedType is null ? (current, NewBlock()) : Split(current);
                    var (all, some) = All(tuple.Elements.Select((element, index) => ((object?)new TupleElement(tuple, index), element)), matched, input);
                    return Bound(pattern, all, Join(unmatched, some), input);
                }

            case ListPattern list:
                {
                    current.Steps.Add(Run(list));
                    var (matched, unmatched) = Split(current);
                    var (all, some) = All(
                        list.Elements.Where(element => element.Subpattern is not null)
                            .Select(element => (element.Subpattern is CatchAllPattern { Binding: null } ? null : (object?)element, element.Subpattern!)),
                        matched);
                    return (all, Join(unmatched, some));
                }

            default:
                throw new InvalidOperationException($"ICE: FlowGraphBuilder has no row for {pattern.GetType().Name}.");
        }
    }

    private (FlowBlock Matched, FlowBlock Unmatched) All(IEnumerable<(object? Read, Pattern Pattern)> parts, FlowBlock current, BindingInput input = default)
    {
        var matched = current;
        var unmatched = new List<FlowBlock>();

        foreach(var (read, pattern) in parts)
        {
            if(read is not null)
            {
                matched.Steps.Add(Run(read));
            }

            var source = read is TupleElement element ? input with { Elements = [.. input.Elements ?? [], element.Index] } : input;
            var (next, failed) = Pattern(pattern, matched, source);
            matched = next;
            unmatched.Add(failed);
        }

        return (matched, Join(unmatched));
    }

    private static (FlowBlock, FlowBlock) Bound(Pattern pattern, FlowBlock matched, FlowBlock unmatched, BindingInput input)
    {
        if(pattern is TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true })
        {
            matched.Steps.Add(Run(pattern));
        }

        if(pattern.Binding is { } binding)
        {
            matched.Steps.Add(new FlowStep(FlowStepKind.Bind, pattern, binding, BindingSource: input.Source, BindingElements: input.Elements));
        }

        return (matched, unmatched);
    }

    private FlowBlock Expression(Expression expression, FlowBlock current, bool isStorageReceiver = false)
    {
        RecordSite(expression.Node, current);
        switch(expression)
        {
            case MemberAccessExpression or IndexExpression or InvocationExpression when HasConditionalReceiver(expression):
                var skipped = new List<FlowBlock>();
                var continued = Postfix(expression, current, skipped, isStorageReceiver);
                skipped.Add(continued);
                return Join(skipped);

            case MemberAccessExpression access when LocalStoragePath.Of(access) is not null || access.Type is ErrorType || IsNestedTupleElement(access):
                current = Expression(access.Receiver, Captured(access, current), isStorageReceiver: true);
                break;

            case BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr }
                or UnaryExpression { OperatorKind: UnaryOperatorKind.LogicalNot }
                or IsPatternExpression:
                {
                    var (whenTrue, whenFalse) = Condition(expression, current);
                    return Join(whenTrue, whenFalse);
                }

            case AssignmentExpression assignment:
                return Assignment(assignment, current);

            case SwapExpression swap:
                return Swap(swap, current);

            case ReplaceExpression replace:
                return Replace(replace, current);

            case CompoundAssignmentExpression compound:
                return WithTarget(compound.Target, current, block => CompoundAssignment(compound, block));

            case CoalesceExpression coalesce:
                {
                    current = Expression(coalesce.Left, current);
                    var (present, absent) = Split(current);
                    current = Join(present, Expression(coalesce.Right, absent));
                    break;
                }

            case SwitchExpression switchExpression:
                current = Selection(switchExpression, current);
                break;

            case ResultPropagationExpression propagation:
                {
                    current = Expression(propagation.Operand, current);
                    current.Steps.Add(Evaluate(propagation));
                    var (success, failure) = Split(current);
                    _ = Statement(propagation.FailureReturn, failure);
                    return success;
                }

            case NewExpression creation when creation.Initializer.Count > 0 || ArgumentInput.Outputs(creation).Any():
                current = Captured(creation, current);
                var outputs = ArgumentInput.Outputs(creation).ToArray();
                foreach(var argument in EmptySpread.InOrder(creation.Arguments, creation.EmptySpreads))
                {
                    current = Expression(argument, current, isStorageReceiver: outputs.Contains(argument));
                }

                if(creation.Initializer.Count == 0)
                {
                    break;
                }

                current.Steps.Add(Run(creation));

                foreach(var entry in creation.Initializer)
                {
                    current = Entry(entry, current);
                }

                break;

            case LambdaExpression lambda:
                if(((object?)lambda.Body ?? lambda.Result) is { } lambdaBody)
                {
                    nested[lambda] = nestedBuilder(lambdaBody, lambda, lambda.Parameters);
                }

                break;

            case AsyncBlockExpression asyncBlock:
                nested[asyncBlock] = nestedBuilder(asyncBlock.Body, asyncBlock, []);
                break;

            case InvocationExpression call:
                current = CallArguments(call, Expression(call.Receiver, current));
                break;

            default:
                var captures = SlotCapture.Of(expression);
                current = Captured(expression, current);
                foreach(var child in BodyWalker.ChildrenOf(expression))
                {
                    if(!captures.Any(capture => ReferenceEquals(capture.Initializer, child)))
                    {
                        current = Child(child, current);
                    }
                }

                break;
        }

        current.Steps.Add(new FlowStep(FlowStepKind.Evaluate, expression, IsStorageReceiver: isStorageReceiver));
        return current;
    }

    private FlowBlock Captured(object owner, FlowBlock current, IReadOnlyList<Expression>? operands = null)
    {
        foreach(var capture in SlotCapture.Of(owner).Where(capture => operands?.Any(argument => ReferenceEquals(argument, capture.Initializer)) != true))
        {
            current = Expression(capture.Initializer, current);
            current.Steps.Add(new FlowStep(FlowStepKind.Declare, capture.Declaration, capture));
        }

        return current;
    }

    private FlowBlock Child(object child, FlowBlock current)
    {
        return child switch
        {
            Expression expression => Expression(expression, current),
            InterpolatedStringHole hole => Expression(hole.Expression, current),
            InterpolatedStringText => current,
            ObjectInitializerAssignment assignment => Entry(assignment, current),
            _ => throw new InvalidOperationException($"ICE: FlowGraphBuilder has no row for a {child.GetType().Name} beneath an expression."),
        };
    }

    private FlowBlock Entry(ObjectInitializerAssignment entry, FlowBlock current)
    {
        RecordSite(entry.Node, current);
        current = Expression(entry.Value, current);
        current.Steps.Add(Evaluate(entry));
        return current;
    }

    private FlowBlock TargetParts(Expression target, FlowBlock current)
    {
        RecordSite(target.Node, current);
        return target switch
        {
            MemberAccessExpression member when member.Type is ErrorType => Captured(member, current),
            MemberAccessExpression member when LocalStoragePath.Of(member) is not null && !NarrowedReceiver(member) => Captured(member, current),
            MemberAccessExpression member => Expression(member.Receiver, Captured(member, current), isStorageReceiver: LocalStoragePath.Of(member) is not null || IsNestedTupleElement(member)
                || member.Receiver is MemberAccessExpression { Receiver: ThisExpression, Type: ITupleType }),
            IndexExpression index => Expression(index.Index, Expression(index.Receiver, Captured(index, current))),
            ExtensionPropertyAccessExpression extension => Expression(extension.Receiver, current),
            TupleLiteralExpression tuple => tuple.Elements.Aggregate(current, (block, element) => TargetParts(element, block)),
            InvocationExpression call => Expression(call, current),
            _ => current,
        };
    }

    internal static bool IsNestedTupleElement(Expression expression)
    {
        return expression is MemberAccessExpression { Member: FieldResult, Receiver: { Type: ITupleType tuple } receiver }
            && (receiver is MemberAccessExpression { Receiver.Type: ITupleType } || tuple.ElementTypes.Any(type => type is ITupleType))
            && IsTupleStorage(receiver);
    }

    private static bool IsTupleStorage(Expression expression)
    {
        return expression switch
        {
            FieldReferenceExpression => true,
            PropertyReferenceExpression { Property.Getter: null or { IsAuto: true } } => true,
            MemberAccessExpression { Receiver: ThisExpression or TypeReferenceExpression } access
                => access.Member is FieldResult or PropertyResult { Property.Getter: null or { IsAuto: true } },
            MemberAccessExpression { Member: FieldResult, Receiver: { Type: ITupleType } receiver } => IsTupleStorage(receiver),
            _ => false,
        };
    }

    private static bool NarrowedReceiver(Expression expression)
    {
        return expression switch
        {
            LocalReferenceExpression local => local.IsNarrowed,
            MemberAccessExpression member => NarrowedReceiver(member.Receiver),
            _ => false,
        };
    }

    private void Leave(FlowBlock current, int depth)
    {
        current.Steps.AddRange(scopes.Take(scopes.Count - depth));
    }

    private static FlowStep Run(object node)
    {
        return new FlowStep(FlowStepKind.Run, node);
    }

    private static FlowStep End(object node)
    {
        return new FlowStep(FlowStepKind.End, node);
    }

    private static FlowStep Evaluate(object node)
    {
        return new FlowStep(FlowStepKind.Evaluate, node);
    }

    private static bool Reachable(FlowBlock from, FlowBlock to)
    {
        var seen = new HashSet<FlowBlock>();
        var pending = new Stack<FlowBlock>();
        pending.Push(from);
        while(pending.TryPop(out var block))
        {
            if(ReferenceEquals(block, to))
            {
                return true;
            }

            if(seen.Add(block))
            {
                foreach(var successor in block.Successors)
                {
                    pending.Push(successor);
                }
            }
        }

        return false;
    }

    private FlowBlock NewBlock()
    {
        var block = new FlowBlock(blocks.Count);
        blocks.Add(block);
        return block;
    }

    private FlowBlock Successor(FlowBlock block)
    {
        var next = NewBlock();
        block.Successors.Add(next);
        return next;
    }

    private (FlowBlock, FlowBlock) Split(FlowBlock block)
    {
        return (Successor(block), Successor(block));
    }

    private FlowBlock Join(FlowBlock left, FlowBlock right)
    {
        return Join([left, right]);
    }

    private FlowBlock Join(IReadOnlyList<FlowBlock> predecessors)
    {
        var joined = NewBlock();

        foreach(var predecessor in predecessors)
        {
            predecessor.Successors.Add(joined);
        }

        return joined;
    }
}