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
/// so breaks from an unconditional loop count. Conditional access stays one expression because it
/// binds nothing. A struct-field target writes storage without reading its local receiver; a class-field
/// target dereferences and reads its receiver.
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
                    otherwise.Steps.Add(End(ifStatement));
                    then = Statement(ifStatement.ThenBranch, then);
                    then.Steps.Add(scopes.Pop());

                    if(ifStatement.ElseBranch is { } elseBranch)
                    {
                        otherwise = Statement(elseBranch, otherwise);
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
                    var (matched, unmatched) = Pattern(test.Pattern, current);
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

    private static (FlowBlock, FlowBlock) Assumed(Expression condition, (FlowBlock WhenTrue, FlowBlock WhenFalse) exits)
    {
        exits.WhenTrue.Steps.Add(new FlowStep(FlowStepKind.Assume, condition));
        exits.WhenFalse.Steps.Add(new FlowStep(FlowStepKind.Assume, condition, Holds: false));
        return exits;
    }

    private static (FlowBlock, FlowBlock) Evaluated(Expression node, FlowBlock whenTrue, FlowBlock whenFalse)
    {
        whenTrue.Steps.Add(Evaluate(node));
        whenFalse.Steps.Add(Evaluate(node));
        return (whenTrue, whenFalse);
    }

    private (FlowBlock Matched, FlowBlock Unmatched) Pattern(Pattern pattern, FlowBlock current)
    {
        RecordSite(pattern.Node, current);
        switch(pattern)
        {
            case CatchAllPattern:
                return Bound(pattern, current, NewBlock());

            case TypeTestPattern test:
                {
                    var (matched, unmatched) = Split(Captured(test, current));

                    if(test.Refinement is { } refinement)
                    {
                        var (refined, unrefined) = Pattern(refinement, matched);
                        matched = refined;
                        unmatched = Join(unmatched, unrefined);
                    }

                    return Bound(pattern, matched, unmatched);
                }

            case ComparisonPattern comparison:
                return Split(Expression(comparison.Bound, current));

            case RegexPattern:
                return Split(current);

            case NegatedPattern negated:
                {
                    var (matched, unmatched) = Pattern(negated.Operand, current);
                    return (unmatched, matched);
                }

            case ConjunctionPattern conjunction:
                return All(conjunction.Operands.Select(operand => ((object?)null, operand)), current);

            case DisjunctionPattern disjunction:
                {
                    var (matched, unmatched) = Pattern(disjunction.Operands[0], current);

                    foreach(var operand in disjunction.Operands.Skip(1))
                    {
                        var (also, neither) = Pattern(operand, unmatched);
                        matched = Join(matched, also);
                        unmatched = neither;
                    }

                    return (matched, unmatched);
                }

            case PropertyPattern property:
                {
                    var (matched, unmatched) = property.TypeTest is { } typeTest ? Pattern(typeTest, current) : Split(current);
                    var (all, some) = All(property.Subpatterns.Select(subpattern => ((object?)subpattern, subpattern.Pattern)), matched);
                    return Bound(pattern, all, Join(unmatched, some));
                }

            case TuplePattern tuple:
                {
                    var (matched, unmatched) = tuple.TestedType is null ? (current, NewBlock()) : Split(current);
                    var (all, some) = All(tuple.Elements.Select((element, index) => ((object?)new TupleElement(tuple, index), element)), matched);
                    return Bound(pattern, all, Join(unmatched, some));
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

    private (FlowBlock Matched, FlowBlock Unmatched) All(IEnumerable<(object? Read, Pattern Pattern)> parts, FlowBlock current)
    {
        var matched = current;
        var unmatched = new List<FlowBlock>();

        foreach(var (read, pattern) in parts)
        {
            if(read is not null)
            {
                matched.Steps.Add(Run(read));
            }

            var (next, failed) = Pattern(pattern, matched);
            matched = next;
            unmatched.Add(failed);
        }

        return (matched, Join(unmatched));
    }

    private static (FlowBlock, FlowBlock) Bound(Pattern pattern, FlowBlock matched, FlowBlock unmatched)
    {
        if(pattern is TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true })
        {
            matched.Steps.Add(Run(pattern));
        }

        if(pattern.Binding is { } binding)
        {
            matched.Steps.Add(new FlowStep(FlowStepKind.Bind, pattern, binding));
        }

        return (matched, unmatched);
    }

    private FlowBlock Expression(Expression expression, FlowBlock current, bool isStorageReceiver = false)
    {
        RecordSite(expression.Node, current);
        switch(expression)
        {
            case MemberAccessExpression access when LocalStoragePath.Of(access) is not null || access.Type is ErrorType:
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
                current = TargetParts(compound.Target, current);
                current.Steps.Add(Run(compound));
                current = Expression(compound.Value, current);
                current.Steps.Add(Evaluate(compound));
                return current;

            case CoalesceExpression coalesce:
                {
                    current = Expression(coalesce.Left, current);
                    var (present, absent) = Split(current);
                    current = Join(present, Expression(coalesce.Right, absent));
                    break;
                }

            case SwitchExpression switchExpression:
                {
                    current = Expression(switchExpression.Scrutinee, current);
                    var exits = new List<FlowBlock>();

                    foreach(var arm in switchExpression.Arms)
                    {
                        current.Steps.Add(Run(arm));
                        scopes.Push(End(arm));
                        var (matched, unmatched) = Pattern(arm.Pattern, current);

                        if(arm.Guard is { } guard)
                        {
                            var (held, failed) = Tested(guard, matched);
                            if(Reachable(matched, failed))
                            {
                                _ = fallibleGuards.Add(arm);
                            }

                            matched = held;
                            unmatched = Join(unmatched, failed);
                        }

                        unmatched.Steps.Add(End(arm) with { Holds = false });
                        matched = Expression(arm.Result, matched);
                        matched.Steps.Add(scopes.Pop() with { SelectionTarget = switchExpression });
                        exits.Add(matched);
                        current = unmatched;
                    }

                    current = Join(exits);
                    break;
                }

            case ResultPropagationExpression propagation:
                {
                    current = Expression(propagation.Operand, current);
                    current.Steps.Add(Evaluate(propagation));
                    var (success, failure) = Split(current);
                    _ = Statement(propagation.FailureReturn, failure);
                    return success;
                }

            case NewExpression { Initializer.Count: > 0 } creation:
                current = Captured(creation, current);
                foreach(var argument in creation.Arguments)
                {
                    current = Expression(argument, current);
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

            default:
                var captures = SlotCapture.Of(expression);
                var operands = expression is InvocationExpression call ? call.Arguments : [];

                // The receiver runs before the call's own captures, as the emitted call evaluates it, so a slot of the method that names the receiver's reads it.
                var receiver = (expression as InvocationExpression)?.Receiver;
                if(receiver is not null)
                {
                    current = Child(receiver, current);
                }

                current = Captured(expression, current, operands);

                foreach(var child in BodyWalker.ChildrenOf(expression))
                {
                    var operand = operands.Any(argument => ReferenceEquals(argument, child));

                    if(!ReferenceEquals(child, receiver) && (operand || !captures.Any(capture => ReferenceEquals(capture.Initializer, child))))
                    {
                        current = Child(child, current);
                    }

                    foreach(var capture in captures.Where(capture => operand && ReferenceEquals(capture.Initializer, child)))
                    {
                        current.Steps.Add(new FlowStep(FlowStepKind.Declare, capture.Declaration, capture));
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

    private FlowBlock Assignment(AssignmentExpression assignment, FlowBlock current)
    {
        current = TargetParts(assignment.Target, current);

        if(!assignment.IsCoalescing)
        {
            current = Expression(assignment.Value, current);
            current.Steps.Add(Evaluate(assignment));
            return current;
        }

        current.Steps.Add(Evaluate(assignment.Target));
        current.Steps.Add(Run(assignment));
        var (present, absent) = Split(current);
        absent = Expression(assignment.Value, absent);
        absent.Steps.Add(Evaluate(assignment));
        return Join(present, absent);
    }

    private FlowBlock TargetParts(Expression target, FlowBlock current)
    {
        RecordSite(target.Node, current);
        return target switch
        {
            MemberAccessExpression member when LocalStoragePath.Of(member) is not null || member.Type is ErrorType => Captured(member, current),
            MemberAccessExpression member => Expression(member.Receiver, Captured(member, current)),
            IndexExpression index => Expression(index.Index, Expression(index.Receiver, Captured(index, current))),
            ExtensionPropertyAccessExpression extension => Expression(extension.Receiver, current),
            TupleLiteralExpression tuple => tuple.Elements.Aggregate(current, (block, element) => TargetParts(element, block)),
            InvocationExpression call => Expression(call, current),
            _ => current,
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