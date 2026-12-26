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
                CsEvaluate { Value: not (CsCall or CsNew) } evaluation =>
                    throw new UnsupportedConstructException($"discard of {evaluation.Value.GetType().Name}"),
                CsBlock nested => Fold(nested, uses),
                CsIf branch => branch with { Then = Fold(branch.Then, uses), Else = branch.Else is null ? null : Fold(branch.Else, uses) },
                CsWhile loop => SimplifyLoop(loop with { Body = Fold(loop.Body, uses) }),
                _ => step,
            };

            if(result is [.., CsDeclarationStatement { Local.Temporary: true, Initial: { } value } previous]
                && uses.GetValueOrDefault(previous.Local) == 1 && Substitute(next, previous.Local, value) is { } folded)
            {
                result[^1] = folded;
            }
            else
            {
                result.Add(next);
            }
        }

        return new CsBlock([.. result]);
    }

    private static CsWhile SimplifyLoop(CsWhile loop)
    {
        return loop is { Condition: CsLiteral { Value: true }, Body.Statements: [CsIf { Then.Statements: [], Else.Statements: [CsBreak] } test, .. var rest] }
            ? new CsWhile(test.Condition, new CsBlock(rest)) : loop;
    }

    private static CsStatement? Substitute(CsStatement next, CsLocal local, CsExpression value)
    {
        bool Uses(CsExpression? expression)
        {
            return expression is CsVariable variable && variable.Local == local;
        }

        return next switch
        {
            CsReturn result when Uses(result.Value) => new CsReturn(value),
            CsDeclarationStatement declaration when Uses(declaration.Initial) => declaration with { Initial = value },
            CsAssign { Target: CsVariable } assign when Uses(assign.Value) => assign with { Value = value },
            CsIf branch when Uses(branch.Condition) => branch with { Condition = value },
            CsEvaluate { Value: CsCall { Target: CsMember { Receiver: CsTypeName }, Arguments: [var argument] } call } when Uses(argument) =>
                new CsEvaluate(call with { Arguments = [value] }),
            _ => null,
        };
    }
}