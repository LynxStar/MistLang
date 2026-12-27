using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private void LowerStatements(IReadOnlyList<Statement> statements)
    {
        foreach(var statement in statements)
        {
            if(refusals is not null)
            {
                InspectStatement(statement);
                continue;
            }

            LowerStatement(statement);
            if(facts.Content.Leaves(statement) || current is [.., Unreachable])
            {
                break;
            }
        }
    }

    private void LowerStatement(Statement statement)
    {
        var enclosing = bound;
        bound = [];
        var (block, start) = (current, current.Count);
        try
        {
            LowerOne(statement);
            foreach(var binding in bound)
            {
                block.Insert(start++, new Declare(binding.Origin, binding, null));
            }
        }
        finally
        {
            bound = enclosing;
        }
    }

    private void LowerOne(Statement statement)
    {
        switch(statement)
        {
            case Block block:
                Emit(Scope(block, () => LowerStatements(block.Statements)));
                break;

            case LocalDeclarationStatement declaration:
                LowerDeclaration(declaration);
                break;

            case ExpressionStatement expression:
                WithLoans(expression.Expression, PrepareLoans(expression.Expression), () => Discard(expression.Expression));
                break;

            case IfStatement branch:
                LowerIf(branch);
                break;

            case WhileStatement or ForStatement:
                LowerLoop(statement);
                break;

            case ForEachStatement each:
                LowerEach(each);
                break;

            case ReturnStatement returned:
                LowerReturn(returned);
                break;

            case BreakStatement:
                Emit(new Break(statement));
                break;

            default:
                throw new UnsupportedConstructException($"statement: {statement.GetType().Name}");
        }
    }

    private void LowerDeclaration(LocalDeclarationStatement declaration)
    {
        if(declaration.Captures.Count > 0)
        {
            throw new UnsupportedConstructException("declaration: dependent captures");
        }

        if(declaration.Local.IsDiscard)
        {
            throw new UnsupportedConstructException("declaration: discard");
        }

        var write = facts.Content.Of(declaration).Writes.FirstOrDefault();
        var initializer = write?.Incoming;
        var referent = write?.Referent;
        var local = LocalOf(declaration.Local);
        if(declaration.Local.IsRef)
        {
            if(declaration.Local.IsReadonly || referent is null || Acquire(referent) is not { } location)
            {
                throw new UnsupportedConstructException("readonly or unbound reference local");
            }

            Emit(new Declare(declaration, local, new Read(referent.Source, location)));
            return;
        }

        var place = new LocalPlace(declaration, local);
        var hold = duties.Local(declaration);
        if(hold.UsedTask)
        {
            throw new UnsupportedConstructException("release: a task that was read, watched or handed on");
        }

        if(initializer is { } initial && hold.BeforeInitializer)
        {
            var lent = PrepareLoans(initial);
            Emit(new Declare(declaration, local, null));
            HoldUntilExit(declaration, declaration.Local, place, hold.Release.IsGuarded, hold.Acquired);
            WithLoans(initial, lent, () =>
            {
                Emit(new Store(declaration, place, Hold(Entering(initial, local.Type))));
                Emit(new Store(declaration, new LocalPlace(declaration, flags[declaration.Local]), Answer(declaration, true)));
            });
            return;
        }

        Initialize(declaration, local, initializer);
        if(hold.Release.IsOwed)
        {
            HoldUntilExit(declaration, declaration.Local, place, hold.Release.IsGuarded, hold.Acquired);
        }
    }

    private void Discard(Expression expression)
    {
        if(expression is SwapExpression swap)
        {
            if(refusals is null)
            {
                LowerSwap(swap);
            }
            else
            {
                Probe(swap);
            }

            return;
        }

        var operation = Lower(expression);
        if(duties.EndsAtStatement(expression))
        {
            var value = Capture(operation);
            Emit(Ending(expression, new LocalPlace(expression, value.Local)));
        }
        else if(operation is not (Copy or Convert { Kind: ConvertKind.Unwrap }))
        {
            Emit(new Evaluate(expression, operation));
        }
    }

    private void LowerIf(IfStatement branch)
    {
        var contained = Scope(branch, () =>
        {
            var edges = facts.Content.Of(branch).Branch!;
            var settled = closedTests;
            var condition = Condition(edges.Test);
            var closed = closedTests > settled && condition is Constant { Value: bool };
            var then = closed && Fails(condition) ? new LoweredBlock(edges.Positive) : Scope(edges.Positive, () => LowerStatements(edges.Positive.Statements));
            var otherwise = edges.Negative switch
            {
                null => null,
                _ when closed && Holds(condition) => null,
                Block block => Scope(block, () => LowerStatements(block.Statements)),
                var nested => Scope(nested, () => LowerStatement(nested)),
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

    private void LowerLoop(Statement loop)
    {
        var plan = facts.Content.Of(loop);
        void lower()
        {
            if(plan.Initializer is { } initial)
            {
                LowerStatement(initial);
            }

            Emit(new Loop(loop, Scope(loop, () => plan.FollowRound(RepeatTest, RoundBody, Iterate))));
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

    private void RepeatTest(Expression test)
    {
        var condition = Condition(test);
        Emit(new Branch(test, condition, new LoweredBlock(test), Leaving(test)));
    }

    private void RoundBody(Block body)
    {
        Emit(Scope(body, () => LowerStatements(body.Statements)));
    }

    private void Iterate(Expression iterator)
    {
        WithLoans(iterator, PrepareLoans(iterator), () => Discard(iterator));
    }

    private void LowerEach(ForEachStatement each)
    {
        var plan = facts.Content.Of(each);
        var collection = plan.Collection!;
        if(!plan.UsesMembers && each.ElementConversion is null && each.Captures.Count == 0 && Same(TypeOf(collection), Close(each.Variable.Type))
            && EnumFacts.Round(TypeOf(collection)) is { } flags)
        {
            Emit(Scope(each, () => LowerFlags(each, plan, flags)));
            return;
        }

        if(TypeClasses.ArrayElement(TypeOf(collection)) is not { } element || !Same(element, Close(each.Variable.Type))
            || each.ElementConversion is not null || each.Captures.Count > 0 || plan.UsesMembers)
        {
            throw new UnsupportedConstructException("foreach over a non-array or converted element");
        }

        Emit(Scope(each, () =>
        {
            var array = Capture(Lower(collection));
            var length = Hold(new ArrayLength(each, array, facts.Integer));
            var index = new LoweredLocal("index", facts.Integer, LoweredLocalKind.Counter, each);
            Emit(new Declare(each, index, new Copy(each, new Constant(each, 0, facts.Integer))));
            var position = new LocalValue(each, index);
            var body = Scope(each, () =>
            {
                plan.FollowRound(RepeatTest, RoundBody, Iterate, () =>
                {
                    var test = Hold(new BinaryOperation(each, BinaryOperatorKind.LessThan, position, length, Truth));
                    Emit(new Branch(each, test, new LoweredBlock(each), Leaving(each)));
                }, variable =>
                {
                    var place = new ElementPlace(each, array, position, element);
                    Emit(new Declare(each, LocalOf(variable), new Read(each, place)));
                });
                var next = Hold(new BinaryOperation(each, BinaryOperatorKind.Add, position, new Constant(each, 1, facts.Integer), facts.Integer));
                Emit(new Store(each, new LocalPlace(each, index), next));
            });
            Emit(new Loop(each, body));
        }));
    }

    private static LoweredBlock Leaving(object? origin)
    {
        var leaving = new LoweredBlock(origin);
        leaving.Statements.Add(new Break(origin));
        return leaving;
    }

    private void LowerReturn(ReturnStatement returned)
    {
        if(returned.IsRef)
        {
            if(facts.Content.Of(returned).Writes is not [{ Kind: WriteKind.Expose, Destination: var source }] || Acquire(source) is not { } location)
            {
                throw new UnsupportedConstructException("reference return without a place");
            }

            Emit(new Return(returned, location) { ByReference = true });
            return;
        }

        if(returned.IsExitCode)
        {
            throw new UnsupportedConstructException("return: exit code");
        }

        if(returned.Value is null)
        {
            Deliver(returned);
            Emit(new Return(returned, null));
            return;
        }

        Reserve(PrepareLoans(returned.Value));
        if(OptionalUnionIsUnit(TypeOf(returned.Value)))
        {
            Discard(returned.Value);
            Emit(new Return(returned, null));
            return;
        }

        var value = Hold(Entering(returned.Value, returned.TargetType is { } target ? Close(target) : delivered));
        Emit(new Return(returned, value));
    }
}