using Mist.Lowering;

namespace Mist.Backends.CSharpTranspiler.Staged;

internal static class TreeCleanup
{
    public static CsProgram Run(CsProgram tree)
    {
        return tree with { Files = [.. tree.Files.Select(Clean)] };
    }

    private static CsFile Clean(CsFile file)
    {
        var type = file.Declaration;
        return file with { Declaration = type with { Methods = [.. type.Methods.Select(Clean)] } };
    }

    internal static CsMethod Clean(CsMethod method)
    {
        var uses = TreeWalk.Expressions(method.Body).OfType<CsVariable>().CountBy(variable => variable.Local).ToDictionary();
        var body = Fold(method.Body, uses);
        if(body.Statements is [CsDelegation initializer, .. var rest])
        {
            return method with { Initializer = initializer, Body = new CsBlock(rest) };
        }

        if(body.Statements.Any(step => step is CsDelegation))
        {
            throw new UnsupportedConstructException("constructor delegation with preceding steps");
        }

        return method with { Body = body };
    }

    private static CsBlock Fold(CsBlock block, Dictionary<CsLocal, int> uses)
    {
        var result = new List<CsStatement>();
        foreach(var step in block.Statements)
        {
            var next = step switch
            {
                CsEvaluate { Value: not (CsCall or CsNew or CsAwait) } evaluation =>
                    throw new UnsupportedConstructException($"discard of {evaluation.Value.GetType().Name}"),
                CsEvaluate evaluation => evaluation with { Value = Inside(evaluation.Value, uses) },
                CsDeclarationStatement { Initial: { } initial } declaration => declaration with { Initial = Inside(initial, uses) },
                CsAssign assign => assign with { Value = Inside(assign.Value, uses) },
                CsTry guarded => new CsTry(Fold(guarded.Body, uses), Fold(guarded.Finally, uses)),
                CsBlock nested => Fold(nested, uses),
                CsIf branch => branch with { Then = Fold(branch.Then, uses), Else = branch.Else is null ? null : Fold(branch.Else, uses) },
                CsWhile loop => SimplifyLoop(loop with { Body = Fold(loop.Body, uses) }),
                _ => step,
            };

            if(next is CsBlock plain && !plain.Statements.Any(inner => inner is CsDeclarationStatement))
            {
                result.AddRange(plain.Statements);
            }
            else if(result is [.., CsIf { Condition: CsVariable { Local.Temporary: true } guard, Else: null } first]
                && next is CsIf { Condition: CsVariable repeated } second && guard.Local == repeated.Local)
            {
                result[^1] = second with { Then = new CsBlock([.. first.Then.Statements, .. second.Then.Statements]) };
            }
            else if(result is [.., CsDeclarationStatement { Local.Temporary: true, Initial: { } value } previous]
                && uses.GetValueOrDefault(previous.Local) == 1 && Substitute(next, previous.Local, value) is { } folded)
            {
                result[^1] = folded;
            }
            else
            {
                result.Add(next);
            }
        }

        return result is [CsBlock only] ? only : new CsBlock([.. result]);
    }

    private static CsExpression Inside(CsExpression expression, Dictionary<CsLocal, int> uses)
    {
        return expression switch
        {
            CsLambda lambda => lambda with { Body = Fold(lambda.Body, uses) },
            CsCall { Arguments: [CsLambda lambda] } call => call with { Arguments = [lambda with { Body = Fold(lambda.Body, uses) }] },
            _ => expression,
        };
    }

    private static CsWhile SimplifyLoop(CsWhile loop)
    {
        return loop is { Condition: CsLiteral { Value: true }, Body.Statements: [CsIf { Then.Statements: [], Else.Statements: [CsBreak] } test, .. var rest] }
            ? new CsWhile(test.Condition, new CsBlock(rest)) : loop;
    }

    private static CsStatement? Substitute(CsStatement next, CsLocal local, CsExpression value)
    {
        CsExpression? replace(CsExpression? expression)
        {
            return expression switch
            {
                CsVariable variable when variable.Local == local => value,
                CsAwait { Work: CsVariable waited } when waited.Local == local => new CsAwait(value),
                CsCall { Target: CsMember { Receiver: CsVariable receiver } member } call
                    when receiver.Local == local && value is CsCall or CsNew && call.Arguments.All(argument => argument is CsVariable or CsLiteral) =>
                    call with { Target = member with { Receiver = value } },
                CsCall { Target: CsMember { Receiver: CsTypeName }, Arguments: [CsVariable argument] } call when argument.Local == local =>
                    call with { Arguments = [value] },
                _ => null,
            };
        }

        return next switch
        {
            CsReturn result when replace(result.Value) is { } returned => new CsReturn(returned),
            CsDeclarationStatement declaration when replace(declaration.Initial) is { } initial => declaration with { Initial = initial },
            CsAssign { Target: CsVariable } assign when replace(assign.Value) is { } assigned => assign with { Value = assigned },
            CsIf branch when replace(branch.Condition) is { } condition => branch with { Condition = condition },
            CsEvaluate evaluation when replace(evaluation.Value) is { } evaluated => new CsEvaluate(evaluated),
            _ => null,
        };
    }
}