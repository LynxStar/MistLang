using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;

namespace Mist.Backends.CSharpTranspiler.Emitter.Cleanup;

internal sealed class TreeCleanup(CsMethod method)
{
    private readonly Dictionary<CsLocal, int> uses = TreeWalk.Expressions(method.Body).OfType<CsVariable>().CountBy(variable => variable.Local).ToDictionary();
    private readonly HashSet<CsLocal> parameters = [.. method.Parameters];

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
        var lambdas = TreeWalk.Expressions(method.Body).OfType<CsLambda>().Select(lambda => lambda.Body);
        var body = new TreeCleanup(method).Fold(Started(method.Body, [.. lambdas.Prepend(method.Body).SelectMany(ReadInCleanup)]));
        foreach(var lambda in TreeWalk.Expressions(body).OfType<CsLambda>().Where(lambda => lambda.Quoted))
        {
            if(lambda.Async || lambda.Body.Statements is not [CsReturn { Value: not null }]
                || TreeWalk.Expressions(lambda.Body).Any(part => part is CsReference or CsChoose or CsAwait or CsNotNull
                    or CsVariable { Local.Passing: not ArgumentPassing.Value } or CsVariable { Local.Storage: Held.OnStackOnly }))
            {
                throw new UnsupportedConstructException("lambda expression tree requiring statements or unsupported expressions");
            }
        }

        var setter = method.Setter is null ? null : Clean(method with
        {
            Body = method.Setter,
            Parameters = method.SetterParameters,
            Setter = null,
        }).Body;
        return ConstructorDelegation.Place(method with { Body = body, Setter = setter });
    }

    private static IEnumerable<CsLocal> ReadInCleanup(CsStatement? statement)
    {
        return statement switch
        {
            CsTry guarded => TreeWalk.Expressions(guarded.Finally).OfType<CsVariable>().Select(variable => variable.Local).Concat(ReadInCleanup(guarded.Body)),
            CsBlock block => block.Statements.SelectMany(ReadInCleanup),
            CsIf branch => ReadInCleanup(branch.Then).Concat(ReadInCleanup(branch.Else)),
            CsWhile loop => ReadInCleanup(loop.Body),
            _ => [],
        };
    }

    /// <summary>
    /// C# does not follow an ownership flag, so a local given its value inside a guarded region and read in that region's
    /// cleanup counts as unassigned there. Such a local starts from the default of its storage.
    /// </summary>
    private static CsBlock Started(CsBlock block, HashSet<CsLocal> late)
    {
        if(late.Count == 0)
        {
            return block;
        }

        CsExpression? within(CsExpression? expression)
        {
            return expression switch
            {
                CsLambda lambda => lambda with { Body = Started(lambda.Body, late) },
                CsCall call => call with { Arguments = [.. call.Arguments.Select(argument => within(argument)!)] },
                _ => expression,
            };
        }

        return new CsBlock([.. block.Statements.Select(step => step switch
        {
            CsDeclarationStatement { Initial: null } declaration when late.Contains(declaration.Local) =>
                declaration with { Initial = new CsDefault(declaration.Local.Type) },
            CsDeclarationStatement declaration => declaration with { Initial = within(declaration.Initial) },
            CsAssign assign => assign with { Value = within(assign.Value)! },
            CsEvaluate evaluation => evaluation with { Value = within(evaluation.Value)! },
            CsTry guarded => new CsTry(Started(guarded.Body, late), Started(guarded.Finally, late)),
            CsBlock nested => Started(nested, late),
            CsIf branch => branch with { Then = Started(branch.Then, late), Else = branch.Else is null ? null : Started(branch.Else, late) },
            CsWhile loop => loop with { Body = Started(loop.Body, late) },
            _ => step,
        })]);
    }

    private CsBlock Fold(CsBlock block)
    {
        var result = new List<CsStatement>();
        var folding = new TemporaryFolding(result, uses, parameters);
        foreach(var step in block.Statements)
        {
            var next = step switch
            {
                CsEvaluate evaluation => evaluation with { Value = Inside(evaluation.Value) },
                CsDeclarationStatement { Initial: { } initial } declaration => declaration with { Initial = Inside(initial) },
                CsAssign assign => assign with { Value = Inside(assign.Value) },
                CsCatch attempt => attempt with { Body = Fold(attempt.Body), Handler = Fold(attempt.Handler) },
                CsTry guarded => new CsTry(Fold(guarded.Body), Fold(guarded.Finally)),
                CsBlock nested => Fold(nested),
                CsIf branch => branch with { Then = Fold(branch.Then), Else = branch.Else is null ? null : Fold(branch.Else) },
                CsWhile loop => SimplifyLoop(loop with { Body = Fold(loop.Body) }),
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
            else
            {
                folding.Append(next);
            }
        }

        return result is [CsBlock only] ? only : new CsBlock([.. result]);
    }

    private CsExpression Inside(CsExpression expression)
    {
        return expression switch
        {
            CsLambda lambda => lambda with { Body = Fold(lambda.Body) },
            CsCall { Arguments.IsEmpty: true } call => call with { Target = Inside(call.Target) },
            CsCall call => call with { Target = Inside(call.Target), Arguments = [.. call.Arguments.Select(Inside)] },
            CsNew creation => creation with { Arguments = [.. creation.Arguments.Select(Inside)] },
            _ => expression,
        };
    }

    private static CsWhile SimplifyLoop(CsWhile loop)
    {
        return loop is { Condition: CsLiteral { Value: true }, Body.Statements: [CsIf { Then.Statements: [], Else.Statements: [CsBreak] } test, .. var rest] }
            ? new CsWhile(test.Condition, new CsBlock(rest)) : loop;
    }
}