using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private void LowerStatements(StepScope frame, IReadOnlyList<Statement> statements)
    {
        var left = false;
        foreach(var statement in statements)
        {
            if(left && statement is not LocalFunctionStatement)
            {
                continue;
            }

            if(refusals is not null)
            {
                InspectStatement(frame, statement);
                continue;
            }

            if(left)
            {
                var block = output.Current;
                var exit = block[^1];
                block.RemoveAt(block.Count - 1);
                LowerStatement(frame, statement);
                block.Add(exit);
                continue;
            }

            LowerStatement(frame, statement);
            left = facts.Content.Leaves(statement) || output.Current is [.., Unreachable];
        }
    }

    private void LowerStatement(StepScope frame, Statement statement)
    {
        WithBindings(frame, nested => LowerOne(nested, statement));
    }

    private void WithBindings(StepScope frame, Action<StepScope> fill)
    {
        var block = output.Current;
        var start = block.Count;
        var bindings = new List<LoweredLocal>();
        fill(frame with { Bindings = bindings });
        foreach(var binding in bindings)
        {
            block.Insert(start++, new Declare(binding.Origin, binding, null));
        }
    }

    private void LowerOne(StepScope frame, Statement statement)
    {
        switch(statement)
        {
            case Block block:
                Emit(Scope(block, () => LowerStatements(frame, block.Statements)));
                break;

            case WithBlockStatement scope:
                Emit(Scope(scope, () => Install(frame, scope)));
                break;

            case LocalFunctionStatement function:
                DeclareFunction(frame, function);
                break;

            case RefRebindStatement rebind:
                if(facts.Content.Of(rebind).Writes is not [{ Kind: WriteKind.RefRebind, Destination.Root.Binding: { } binding, Referent: { } source }]
                    || facts.Content.Escapes(facts.Body, rebind) || Acquire(frame, source) is not { } place)
                {
                    throw new UnsupportedConstructException("reference rebind without a surviving place");
                }

                Emit(new Store(rebind, new LocalPlace(rebind, LocalOf(binding)), place) { Rebind = true });
                break;

            case TupleDeconstructionStatement tuple:
                Deconstruct(frame, tuple);
                break;

            case LocalDeclarationStatement declaration:
                LowerDeclaration(frame, declaration);
                break;

            case ExpressionStatement expression:
                void evaluate()
                {
                    WithLoans(frame, expression.Expression, PrepareLoans(frame, expression.Expression), () => Discard(frame, expression.Expression));
                }

                if(duties.StatementHolds(expression.Expression))
                {
                    Emit(Scope(expression, evaluate));
                }
                else
                {
                    evaluate();
                }

                break;

            case IfStatement branch:
                LowerIf(frame, branch);
                break;

            case WhileStatement or ForStatement:
                LowerLoop(frame, statement);
                break;

            case ForEachStatement each:
                LowerEach(frame, each);
                break;

            case ReturnStatement returned:
                LowerReturn(frame, returned);
                break;

            case BreakStatement:
                Emit(new Break(statement));
                break;

            default:
                throw new UnsupportedConstructException($"statement: {statement.GetType().Name}");
        }
    }

    private void LowerDeclaration(StepScope frame, LocalDeclarationStatement declaration)
    {
        var plan = facts.Content.Of(declaration);
        if(!plan.Operands.IsEmpty)
        {
            ReadCaptures(frame, plan);
        }

        if(declaration.Local.IsDiscard)
        {
            throw new UnsupportedConstructException("declaration: discard");
        }

        var write = plan.Writes.FirstOrDefault();
        var initializer = write?.Incoming;
        var referent = write?.Referent;
        var local = LocalOf(declaration.Local);
        if(declaration.Local.IsRef)
        {
            if(referent is null)
            {
                Emit(new Declare(declaration, local, null));
                return;
            }

            if(Acquire(frame, referent) is not { } location)
            {
                throw new UnsupportedConstructException("readonly or unbound reference local");
            }

            Emit(new Declare(declaration, local, new Read(referent.Source, location)));
            return;
        }

        var place = new LocalPlace(declaration, local);
        var hold = duties.Local(declaration);

        if(initializer is { } initial && hold.BeforeInitializer)
        {
            var lent = PrepareLoans(frame, initial);
            Emit(new Declare(declaration, local, null));
            HoldUntilExit(frame, declaration, declaration.Local, place, hold.Release.IsGuarded, hold.Acquired);
            WithLoans(frame, initial, lent, () =>
            {
                Emit(new Store(declaration, place, Hold(Entering(frame, initial, local.Type))));
                Acquired(declaration, declaration.Local);
            });
            return;
        }

        Initialize(frame, declaration, local, initializer);
        if(hold.Release.IsOwed)
        {
            HoldUntilExit(frame, declaration, declaration.Local, place, hold.Release.IsGuarded, hold.Acquired);
        }
    }

    private void Discard(StepScope frame, Expression expression)
    {
        if(expression is SwapExpression swap)
        {
            if(refusals is null)
            {
                LowerSwap(frame, swap);
            }
            else
            {
                Probe(frame, swap);
            }

            return;
        }

        var operation = Lower(frame, expression);
        if(duties.EndsAtStatement(expression))
        {
            var value = Capture(operation);
            Emit(Ending(frame, expression, new LocalPlace(expression, value.Local)));
        }
        else if(operation is not (Copy or Convert { Kind: ConvertKind.Unwrap }))
        {
            Emit(new Evaluate(expression, operation));
        }
    }

    private void LowerIf(StepScope frame, IfStatement branch)
    {
        var contained = Scope(branch, () =>
        {
            HoldBindings(frame, branch);
            var edges = facts.Content.Of(branch).Branch!;
            var (condition, settled) = frame.Evaluate(test => Condition(test, edges.Test));
            var closed = settled && condition is Constant { Value: bool };
            var then = closed && Fails(condition) ? new LoweredBlock(edges.Positive) : Scope(edges.Positive, () => LowerStatements(frame, edges.Positive.Statements));
            var otherwise = edges.Negative switch
            {
                null => null,
                _ when closed && Holds(condition) => null,
                Block block => Scope(block, () => LowerStatements(frame, block.Statements)),
                var nested => Scope(nested, () => LowerStatement(frame, nested)),
            };
            Emit(new Branch(branch, condition, then, otherwise));
        });

        Splice(contained, branch.ConditionBinds);
    }

    private void Splice(LoweredBlock block, bool keep)
    {
        if(keep || block.Statements.Exists(statement => statement is Declare { Local.IsTemporary: false }))
        {
            Emit(block);
            return;
        }

        foreach(var statement in block.Statements)
        {
            Emit(statement);
        }
    }

    private void LowerLoop(StepScope frame, Statement loop)
    {
        var plan = facts.Content.Of(loop);
        void lower()
        {
            if(plan.Initializer is { } initial)
            {
                LowerStatement(frame, initial);
            }

            Emit(new Loop(loop, Scope(loop, () =>
            {
                HoldBindings(frame, loop);
                FollowRound(frame, plan);
            })));
        }

        if(loop is ForStatement)
        {
            Emit(Scope(loop, lower));
        }
        else
        {
            lower();
        }
    }

    private void FollowRound(StepScope frame, StepContent plan, Action? move = null, Action<LocalVariable>? bind = null, Action<Block>? body = null)
    {
        plan.FollowRound(test => RepeatTest(frame, test), body ?? (block => RoundBody(frame, block)),
            iterator => Iterate(frame, iterator), move, bind);
    }

    private void RepeatTest(StepScope frame, Expression test)
    {
        var condition = Condition(frame, test);
        Emit(new Branch(test, condition, new LoweredBlock(test), Leaving(test)));
    }

    private void RoundBody(StepScope frame, Block body)
    {
        Emit(Scope(body, () => LowerStatements(frame, body.Statements)));
    }

    private void Iterate(StepScope frame, Expression iterator)
    {
        WithLoans(frame, iterator, PrepareLoans(frame, iterator), () => Discard(frame, iterator));
    }

    private static LoweredBlock Leaving(object? origin)
    {
        var leaving = new LoweredBlock(origin);
        leaving.Statements.Add(new Break(origin));
        return leaving;
    }

    private void LowerReturn(StepScope frame, ReturnStatement returned)
    {
        if(returned.IsRef)
        {
            if(facts.Content.Of(returned).Writes is not [{ Kind: WriteKind.Expose, Destination: var source }] || Acquire(frame, source) is not { } location)
            {
                throw new UnsupportedConstructException("reference return without a place");
            }

            Emit(new Return(returned, location) { ByReference = true });
            return;
        }

        if(returned.Value is null)
        {
            Deliver(returned);
            Emit(new Return(returned, frame.Entry ? new Constant(returned, 0, facts.Integer) : null));
            return;
        }

        Reserve(frame, PrepareLoans(frame, returned.Value));
        if(OptionalUnionIsUnit(TypeOf(returned.Value)))
        {
            Discard(frame, returned.Value);
            Emit(new Return(returned, frame.Entry ? new Constant(returned, 0, facts.Integer) : null));
            return;
        }

        var value = Hold(Entering(frame, returned.Value, returned.TargetType is { } target ? Close(target) : frame.Result));
        Emit(new Return(returned, value));
    }
}