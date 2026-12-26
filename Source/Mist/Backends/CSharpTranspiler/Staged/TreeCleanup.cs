using System.Collections.Immutable;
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
        var lambdas = TreeWalk.Expressions(method.Body).OfType<CsLambda>().Select(lambda => lambda.Body);
        var body = Hosted(Fold(Started(method.Body, [.. lambdas.Prepend(method.Body).SelectMany(ReadInCleanup)]), uses), method.Parameters, uses);
        if(body.Statements is [CsDelegation initializer, .. var rest])
        {
            return method with { Initializer = initializer, Body = new CsBlock(rest) };
        }

        if(Delegates(body))
        {
            throw new UnsupportedConstructException("constructor delegation after other steps or inside a guarded region");
        }

        return method with { Body = body };
    }

    /// <summary>
    /// A delegation runs before the body and can hold only expressions. Inputs read into temporaries directly before it
    /// are named in it when each is a parameter or a literal read once: nothing runs between those reads and the
    /// delegation, so the delegation reads the same values in the same order.
    /// </summary>
    private static CsBlock Hosted(CsBlock body, ImmutableArray<CsLocal> parameters, Dictionary<CsLocal, int> uses)
    {
        var reads = body.Statements.TakeWhile(step => step is CsDeclarationStatement).Cast<CsDeclarationStatement>().ToList();
        if(reads.Count == 0 || body.Statements.ElementAtOrDefault(reads.Count) is not CsDelegation chain)
        {
            return body;
        }

        var read = reads.ToDictionary(declaration => declaration.Local, declaration => declaration.Initial);
        var named = chain.Arguments.OfType<CsVariable>().Select(argument => argument.Local).ToHashSet();
        var movable = reads.All(declaration => declaration.Local.Temporary && uses.GetValueOrDefault(declaration.Local) == 1 && named.Contains(declaration.Local)
            && (declaration.Initial is CsLiteral || (declaration.Initial is CsVariable source && parameters.Contains(source.Local))));
        if(!movable)
        {
            return body;
        }

        var arguments = chain.Arguments.Select(argument => argument is CsVariable variable && read.TryGetValue(variable.Local, out var value) ? value! : argument);
        return new CsBlock([chain with { Arguments = [.. arguments] }, .. body.Statements.Skip(reads.Count + 1)]);
    }

    private static bool Delegates(CsStatement? statement)
    {
        return statement switch
        {
            CsDelegation => true,
            CsTry guarded => Delegates(guarded.Body),
            CsBlock block => block.Statements.Any(Delegates),
            _ => false,
        };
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