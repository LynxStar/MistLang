using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Lowering;

internal sealed partial class BodyLowering
{
    private void LowerStatements(IReadOnlyList<Statement> statements)
    {
        foreach(var statement in statements)
        {
            LowerStatement(statement);
        }
    }

    /// <summary>
    /// Lowers one statement. The locals its patterns bind are declared just before it, so every branch of the statement
    /// that reads one sees the same local.
    /// </summary>
    private void LowerStatement(Statement statement)
    {
        var enclosing = bound;
        bound = [];
        var start = current.Count;
        LowerOne(statement);

        // Every operand of the statement has settled by now, so nothing still counts positions in this block.
        foreach(var binding in bound)
        {
            current.Insert(start++, new Declare(binding.Origin, binding, null));
        }

        bound = enclosing;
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
                Discard(expression.Expression);
                break;

            case IfStatement branch:
                LowerIf(branch);
                break;

            case WhileStatement loop:
                LowerWhile(loop);
                break;

            case ForStatement loop:
                LowerFor(loop);
                break;

            case ReturnStatement returned:
                LowerReturn(returned);
                break;

            case BreakStatement:
                ReleaseLeaving(loop: true, statement);
                Emit(new Break(statement));
                break;

            default:
                Refuse($"statement: {statement.GetType().Name}");
                break;
        }
    }

    private void LowerDeclaration(LocalDeclarationStatement declaration)
    {
        if(declaration.Captures.Count > 0)
        {
            Refuse("declaration: dependent captures");
        }

        if(declaration.Local.IsDiscard)
        {
            Refuse("declaration: discard");
        }

        var release = LifetimeRelease.None;
        if(Owned(declaration.Local.Type))
        {
            _ = ownedLocals.Add(declaration.Local);
            release = Lifetimes.ReleaseOf(declaration);
            if(release == LifetimeRelease.Guarded)
            {
                Refuse("release: guarded, the local gives its value away on some paths only");
            }

            if(declaration.Initializer is null)
            {
                Refuse("release: owned local declared without a value");
            }

            moved = declaration.Initializer;
        }

        var local = LocalOf(declaration.Local);
        if(declaration.Initializer is null)
        {
            Emit(new Declare(declaration, local, null));
            return;
        }

        Emit(new Declare(declaration, local, Entering(declaration.Initializer, local.Type)));
        if(release == LifetimeRelease.AtExit)
        {
            // The block that declares the local releases it, on every way out of the block.
            frames[^1].Owned.Add(local);
        }
    }

    /// <summary>
    /// A statement that only wants what the expression does. A call stays a statement; a value nobody reads needs
    /// nothing more once its operands have run.
    /// </summary>
    private void Discard(Expression expression)
    {
        var operation = Lower(expression);
        if(operation is Call or Construct)
        {
            Emit(new Evaluate(expression, operation));
        }
    }

    private void LowerIf(IfStatement branch)
    {
        if(branch.ConditionBinds && facts.Milestone < 2)
        {
            Refuse("pattern: binding in a condition");
        }

        // The bindings a condition introduces live in a block of their own, so they end with the statement.
        var contained = Scope(branch, () =>
        {
            var condition = Value(branch.Condition);
            var then = Scope(branch.ThenBranch, () => LowerStatements(branch.ThenBranch.Statements));
            var otherwise = branch.ElseBranch switch
            {
                null => null,
                Block block => Scope(block, () => LowerStatements(block.Statements)),
                var nested => Scope(nested, () => LowerStatement(nested)),
            };
            Emit(new Branch(branch, condition, then, otherwise));
        });

        Splice(contained, branch.ConditionBinds);
    }

    /// <summary>
    /// Adds a block's statements to the current block, or the block itself when it must bound the life of what it
    /// declares.
    /// </summary>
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
        if(loop.ConditionBinds && facts.Milestone < 2)
        {
            Refuse("pattern: binding in a condition");
        }

        var body = Scope(loop, () =>
        {
            var condition = Value(loop.Condition);
            Emit(new Branch(loop.Condition, condition, new LoweredBlock(loop.Condition), Leaving(loop.Condition)));
            Emit(Scope(loop.Body, () => LowerStatements(loop.Body.Statements)));
        }, loop: true);

        Emit(new Loop(loop, body));
    }

    private void LowerFor(ForStatement loop)
    {
        // The initializer's local belongs to the loop, so the loop sits in a block with it. The step runs after the
        // body's block; a break leaves before it, and the source has no way to skip to the next round.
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
                    var condition = Value(loop.Condition);
                    Emit(new Branch(loop.Condition, condition, new LoweredBlock(loop.Condition), Leaving(loop.Condition)));
                }

                Emit(Scope(loop.Body, () => LowerStatements(loop.Body.Statements)));
                if(loop.Iterator is not null)
                {
                    Discard(loop.Iterator);
                }
            }, loop: true);

            Emit(new Loop(loop, body));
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
            Refuse("return: by reference");
        }

        if(returned.IsExitCode)
        {
            Refuse("return: exit code");
        }

        if(returned.Value is null)
        {
            ReleaseLeaving(loop: false, returned);
            Emit(new Return(returned, null));
            return;
        }

        if(OptionalUnionIsUnit(returned.Value.Type))
        {
            Discard(returned.Value);
            ReleaseLeaving(loop: false, returned);
            Emit(new Return(returned, null));
            return;
        }

        // The result is evaluated first; what the body still owns is released between that and leaving.
        moved = returned.Value;
        var value = Hold(Entering(returned.Value, returned.TargetType ?? method.ReturnType));
        ReleaseLeaving(loop: false, returned);
        Emit(new Return(returned, value));
    }
}