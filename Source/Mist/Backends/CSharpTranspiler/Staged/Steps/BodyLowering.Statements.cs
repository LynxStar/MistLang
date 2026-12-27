using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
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
            if(current.Count > 0 && current[^1] is Return or Break or Continue or Unreachable)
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

            case WhileStatement loop:
                LowerWhile(loop);
                break;

            case ForEachStatement each:
                LowerEach(each);
                break;

            case ForStatement loop:
                LowerFor(loop);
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

        var (initializer, referent) = facts.Content.Binding(declaration);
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
        if(initializer is { } initial && duties.FilledLate(declaration) && Planned(declaration, local.Type) is var late and not ReleaseWhen.None)
        {
            var lent = PrepareLoans(initial, initializer: true);
            Emit(new Declare(declaration, local, null));
            HoldUntilExit(declaration, declaration.Local, place, late, false);
            WithLoans(initial, lent, () =>
            {
                Emit(new Store(declaration, place, Hold(Entering(initial, local.Type))));
                Emit(new Store(declaration, new LocalPlace(declaration, flags[declaration.Local]), Answer(declaration, true)));
            });
            return;
        }

        Initialize(declaration, local, initializer);
        HoldUntilExit(declaration, declaration.Local, place, Planned(declaration, local.Type), initializer is not null);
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
        if(duties.EndsAtStatement(expression, operation.Type))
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
            var settled = closedTests;
            var condition = Condition(branch.Condition, repeated: false);
            var closed = closedTests > settled && condition is Constant { Value: bool };
            var then = closed && Fails(condition) ? new LoweredBlock(branch.ThenBranch) : Scope(branch.ThenBranch, () => LowerStatements(branch.ThenBranch.Statements));
            var otherwise = branch.ElseBranch switch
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

    private void LowerWhile(WhileStatement loop)
    {
        var body = Scope(loop, () =>
        {
            var condition = Condition(loop.Condition, repeated: true);
            Emit(new Branch(loop.Condition, condition, new LoweredBlock(loop.Condition), Leaving(loop.Condition)));
            Emit(Scope(loop.Body, () => LowerStatements(loop.Body.Statements)));
        });

        Emit(new Loop(loop, body));
    }

    private void LowerFor(ForStatement loop)
    {
        Emit(Scope(loop, () =>
        {
            if(loop.Initializer is not null)
            {
                LowerStatement(loop.Initializer);
            }

            var body = Scope(loop, () =>
            {
                if(loop.Condition is not null)
                {
                    var condition = Condition(loop.Condition, repeated: true);
                    Emit(new Branch(loop.Condition, condition, new LoweredBlock(loop.Condition), Leaving(loop.Condition)));
                }

                Emit(Scope(loop.Body, () => LowerStatements(loop.Body.Statements)));
                if(loop.Iterator is not null)
                {
                    WithLoans(loop.Iterator, PrepareLoans(loop.Iterator, repeated: true), () => Discard(loop.Iterator));
                }
            });

            Emit(new Loop(loop, body));
        }));
    }

    private void LowerEach(ForEachStatement each)
    {
        if(TypeClasses.ArrayElement(TypeOf(each.Collection)) is not { } element || !Same(element, Close(each.Variable.Type))
            || each.ElementConversion is not null || each.Captures.Count > 0 || each.GetEnumerator is not null)
        {
            throw new UnsupportedConstructException("foreach over a non-array or converted element");
        }

        Emit(Scope(each, () =>
        {
            var array = Capture(Lower(each.Collection));
            var length = Hold(new ArrayLength(each, array, facts.Integer));
            var index = new LoweredLocal("index", facts.Integer, LoweredLocalKind.Counter, each);
            Emit(new Declare(each, index, new Copy(each, new Constant(each, 0, facts.Integer))));
            var position = new LocalValue(each, index);
            var body = Scope(each, () =>
            {
                var test = Hold(new BinaryOperation(each, BinaryOperatorKind.LessThan, position, length, Truth));
                Emit(new Branch(each, test, new LoweredBlock(each), Leaving(each)));
                var place = new ElementPlace(each, array, position, element);
                Emit(new Declare(each, LocalOf(each.Variable), new Read(each, place)));
                Emit(Scope(each.Body, () => LowerStatements(each.Body.Statements)));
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
            if(facts.Content.Exposed(returned) is not { } source || Acquire(source) is not { } location)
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