using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Branches expose bindings only on matching paths; literal conditions have only their reachable exit,
/// so breaks from an unconditional loop count. Conditional access stays one expression because it
/// binds nothing. A struct-field target writes storage without reading its local receiver; a class-field
/// target dereferences and reads its receiver.
/// </summary>
internal sealed class FlowGraphBuilder
{
    private readonly List<FlowBlock> blocks = [];
    private readonly Dictionary<object, FlowGraph> nested = new(ReferenceEqualityComparer.Instance);
    private readonly List<FlowLoop> loops = [];
    private readonly Stack<(FlowBlock Exit, int Depth)> breakTargets = new();
    private readonly Stack<object> scopes = new();
    private readonly FlowBlock exit;

    private Dictionary<object, List<LocalVariable>> entries = new(ReferenceEqualityComparer.Instance);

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
        var builder = new FlowGraphBuilder(nestedBuilder) { entries = PatternBindings.Entries(root) };
        var entry = builder.NewBlock();

        foreach(var variable in introduced)
        {
            entry.Steps.Add(new FlowStep(FlowStepKind.Introduce, introducer!, variable));
        }

        var end = root switch
        {
            Statement statement => builder.Statement(statement, entry),
            Expression expression => builder.Expression(expression, entry),
            _ => throw new InvalidOperationException($"ICE: no flow can be built over a {root.GetType().Name} root."),
        };

        end.Successors.Add(builder.exit);

        return new FlowGraph(entry, builder.exit, builder.blocks, builder.loops, builder.nested);
    }

    private FlowBlock Statement(Statement statement, FlowBlock current)
    {
        switch(statement)
        {
            case Block block:
                scopes.Push(block);

                foreach(var inner in block.Statements)
                {
                    current = Statement(inner, current);
                }

                _ = scopes.Pop();
                current.Steps.Add(new FlowStep(FlowStepKind.Leave, block));
                return current;

            case ExpressionStatement expressionStatement:
                return Expression(expressionStatement.Expression, current);

            case LocalDeclarationStatement declaration:
                if(declaration.Initializer is { } initializer)
                {
                    current = Expression(initializer, current);
                }

                current.Steps.Add(new FlowStep(FlowStepKind.Declare, declaration, declaration.Local));
                return current;

            case TupleDeconstructionStatement deconstruction:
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
                    var (then, otherwise) = Condition(ifStatement.Condition, current);
                    var key = Binds(ifStatement.Condition) ? ifStatement.Condition : null;
                    then = Within(key, () => Statement(ifStatement.ThenBranch, Entered(ifStatement.ThenBranch, then)));
                    Left(otherwise, key);

                    if(ifStatement.ElseBranch is { } elseBranch)
                    {
                        otherwise = Statement(elseBranch, otherwise);
                    }

                    return Join(then, otherwise);
                }

            case WhileStatement whileStatement:
                return Loop(current, header => Condition(whileStatement.Condition, header), whileStatement.Body, iterator: null,
                    Binds(whileStatement.Condition) ? whileStatement.Condition : null);

            case ForStatement forStatement:
                {
                    var scoped = forStatement.Initializer is LocalDeclarationStatement;

                    if(scoped)
                    {
                        scopes.Push(forStatement);
                    }

                    if(forStatement.Initializer is { } forInitializer)
                    {
                        current = Statement(forInitializer, current);
                    }

                    var after = Loop(
                        current,
                        header => forStatement.Condition is { } condition ? Condition(condition, header) : (header, NewBlock()),
                        forStatement.Body,
                        forStatement.Iterator,
                        Binds(forStatement.Condition) || Binds(forStatement.Iterator) ? (object?)forStatement.Condition ?? forStatement.Iterator : null);

                    if(scoped)
                    {
                        _ = scopes.Pop();
                        after.Steps.Add(new FlowStep(FlowStepKind.Leave, forStatement));
                    }

                    return after;
                }

            case ForEachStatement forEach:
                current = Expression(forEach.Collection, current);

                return Loop(
                    current,
                    header =>
                    {
                        var body = Successor(header);
                        body.Steps.Add(new FlowStep(FlowStepKind.Introduce, forEach, forEach.Variable));
                        return (body, Successor(header));
                    },
                    forEach.Body,
                    iterator: null);

            case WithBlockStatement withBlock:
                current = Expression(withBlock.Value, current);

                if(withBlock.Binding is { } binding)
                {
                    current.Steps.Add(new FlowStep(FlowStepKind.Introduce, withBlock, binding));
                }

                return Statement(withBlock.Body, current);

            case LocalFunctionStatement function:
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
        Func<FlowBlock, (FlowBlock Body, FlowBlock Exit)> head,
        Block body,
        Expression? iterator,
        object? key = null)
    {
        var header = Successor(current);
        var (bodyEntry, loopExit) = head(header);

        breakTargets.Push((loopExit, scopes.Count));
        var bodyEnd = Within(key, () =>
        {
            var end = Statement(body, Entered(body, bodyEntry));
            _ = breakTargets.Pop();
            return iterator is { } step ? Expression(step, end) : end;
        });

        Left(loopExit, key);
        bodyEnd.Successors.Add(header);
        loops.Add(new FlowLoop(header, bodyEnd, body));
        return loopExit;
    }

    private (FlowBlock WhenTrue, FlowBlock WhenFalse) Condition(Expression condition, FlowBlock current)
    {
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
                    var (matched, unmatched) = Pattern(test.Pattern, current);
                    var exits = Assumed(test, Evaluated(test, matched, unmatched));
                    return (Entered(test, exits.Item1), exits.Item2);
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
        switch(pattern)
        {
            case CatchAllPattern:
                return Bound(pattern, current, NewBlock());

            case TypeTestPattern test:
                {
                    var (matched, unmatched) = Split(current);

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
                return All(conjunction.Operands, current);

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
                    var (all, some) = All(property.Subpatterns.Select(subpattern => subpattern.Pattern), matched);
                    return Bound(pattern, all, Join(unmatched, some));
                }

            case TuplePattern tuple:
                {
                    var (matched, unmatched) = tuple.TestedType is null ? (current, NewBlock()) : Split(current);
                    var (all, some) = All(tuple.Elements, matched);
                    return Bound(pattern, all, Join(unmatched, some));
                }

            case ListPattern list:
                {
                    var (matched, unmatched) = Split(current);
                    var (all, some) = All(list.Elements.Select(element => element.Subpattern).OfType<Pattern>(), matched);
                    return (all, Join(unmatched, some));
                }

            default:
                throw new InvalidOperationException($"ICE: FlowGraphBuilder has no row for {pattern.GetType().Name}.");
        }
    }

    private (FlowBlock Matched, FlowBlock Unmatched) All(IEnumerable<Pattern> patterns, FlowBlock current)
    {
        var matched = current;
        var unmatched = new List<FlowBlock>();

        foreach(var pattern in patterns)
        {
            var (next, failed) = Pattern(pattern, matched);
            matched = next;
            unmatched.Add(failed);
        }

        return (matched, Join(unmatched));
    }

    private static (FlowBlock, FlowBlock) Bound(Pattern pattern, FlowBlock matched, FlowBlock unmatched)
    {
        if(pattern.Binding is { } binding)
        {
            matched.Steps.Add(new FlowStep(FlowStepKind.Bind, pattern, binding));
        }

        return (matched, unmatched);
    }

    private FlowBlock Expression(Expression expression, FlowBlock current, bool isStorageReceiver = false)
    {
        switch(expression)
        {
            case MemberAccessExpression access when LocalStoragePath.Of(access) is not null || access.Type is ErrorType:
                current = Expression(access.Receiver, current, isStorageReceiver: true);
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

            case CompoundAssignmentExpression compound:
                current = Expression(compound.Value, TargetParts(compound.Target, current));
                current.Steps.Add(Evaluate(compound));
                return current;

            case ReplaceExpression replace:
                current = TargetParts(replace.Slot, Expression(replace.Value, current));
                current.Steps.Add(Evaluate(replace.Slot));
                current.Steps.Add(Evaluate(replace));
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
                        var (matched, unmatched) = Pattern(arm.Pattern, current);
                        var key = PatternBindings.Sites([switchExpression]).Any(site => ReferenceEquals(site.Test, arm)) || Binds(arm.Guard) || Binds(arm.Result) ? arm : null;

                        exits.Add(Within(key, () =>
                        {
                            if(arm.Guard is { } guard)
                            {
                                var (held, failed) = Condition(guard, matched);
                                matched = held;
                                unmatched = Join(unmatched, failed);
                            }

                            return Expression(arm.Result, Entered(arm, matched));
                        }));
                        Left(unmatched, key);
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
                foreach(var child in BodyWalker.ChildrenOf(expression))
                {
                    current = Child(child, current);
                }

                break;
        }

        current.Steps.Add(new FlowStep(FlowStepKind.Evaluate, expression, IsStorageReceiver: isStorageReceiver));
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

            if(CallArguments.IsOperatorCall(assignment.Target))
            {
                current.Steps.Add(Evaluate(assignment.Target));
            }

            current.Steps.Add(Evaluate(assignment));
            return current;
        }

        current.Steps.Add(Evaluate(assignment.Target));
        var (present, absent) = Split(current);
        absent = Expression(assignment.Value, absent);
        absent.Steps.Add(Evaluate(assignment));
        return Join(present, absent);
    }

    private FlowBlock TargetParts(Expression target, FlowBlock current)
    {
        return target switch
        {
            MemberAccessExpression member when LocalStoragePath.Of(member) is not null || member.Type is ErrorType => current,
            MemberAccessExpression member => Expression(member.Receiver, current),
            IndexExpression index => Expression(index.Index, Expression(index.Receiver, current)),
            ExtensionPropertyAccessExpression extension => Expression(extension.Receiver, current),
            InvocationExpression call => Expression(call, current),
            _ => current,
        };
    }

    /// <summary>
    /// A pattern variable lives for its pattern's scope (<see cref="PatternBindings.ScopeEnd"/>): the branch, loop body and
    /// iterator, or arm that a test in a condition or arm guards, so its key is left where that region ends, on the exit taken
    /// when the test fails, and by every jump out of the region.
    /// </summary>
    private FlowBlock Within(object? key, Func<FlowBlock> build)
    {
        if(key is null)
        {
            return build();
        }

        scopes.Push(key);
        var end = build();
        _ = scopes.Pop();
        Left(end, key);
        return end;
    }

    private FlowBlock Entered(object region, FlowBlock current)
    {
        if(entries.TryGetValue(region, out var bound))
        {
            foreach(var binding in bound)
            {
                current.Steps.Add(new FlowStep(FlowStepKind.Enter, region, binding));
            }
        }

        return current;
    }

    private static void Left(FlowBlock block, object? key)
    {
        if(key is not null)
        {
            block.Steps.Add(new FlowStep(FlowStepKind.Leave, key));
        }
    }

    private static bool Binds(Expression? condition)
    {
        return condition is not null && PatternBindings.Sites(BodyWalker.DescendantsAndSelf(condition)).Count != 0;
    }

    private void Leave(FlowBlock current, int depth)
    {
        foreach(var scope in scopes.Take(scopes.Count - depth))
        {
            current.Steps.Add(new FlowStep(FlowStepKind.Leave, scope));
        }
    }

    private static FlowStep Evaluate(object node)
    {
        return new FlowStep(FlowStepKind.Evaluate, node);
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