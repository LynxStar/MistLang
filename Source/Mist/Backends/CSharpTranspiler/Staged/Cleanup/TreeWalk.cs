using Mist.Backends.CSharpTranspiler.Staged.Storage;

namespace Mist.Backends.CSharpTranspiler.Staged.Cleanup;

internal static class TreeWalk
{
    public static IEnumerable<CsExpression> Expressions(CsStatement? statement)
    {
        return statement switch
        {
            null or CsBreak or CsThrow => [],
            CsBlock block => block.Statements.SelectMany(Expressions),
            CsDeclarationStatement declare => Visit(declare.Initial),
            CsAssign assign => Visit(assign.Target).Concat(Visit(assign.Value)),
            CsReleaseElements release => Visit(release.Array),
            CsEvaluate evaluate => Visit(evaluate.Value),
            CsIf branch => Visit(branch.Condition).Concat(Expressions(branch.Then)).Concat(Expressions(branch.Else)),
            CsWhile loop => Visit(loop.Condition).Concat(Expressions(loop.Body)),
            CsReturn returned => Visit(returned.Value),
            CsCatch attempt => Expressions(attempt.Body).Concat(Expressions(attempt.Handler)),
            CsTry guarded => Expressions(guarded.Body).Concat(Expressions(guarded.Finally)),
            CsDelegation chain => chain.Arguments.SelectMany(Visit),
            _ => throw new InvalidOperationException(statement.GetType().Name),
        };
    }

    private static IEnumerable<CsExpression> Visit(CsExpression? expression)
    {
        if(expression is null)
        {
            return [];
        }

        var children = expression switch
        {
            CsLiteral or CsDefault or CsTypeOf or CsVariable or CsThis or CsTypeName => [],
            CsIs check => Visit(check.Value),
            CsNotNull test => Visit(test.Value),
            CsAwait wait => Visit(wait.Work),
            CsLambda lambda => Expressions(lambda.Body),
            CsConditional conditional => Visit(conditional.Condition).Concat(Visit(conditional.Then)).Concat(Visit(conditional.Else)),
            CsChoose choice => Visit(choice.Condition).Concat(Visit(choice.Then)).Concat(Visit(choice.Else)),
            CsMember member => Visit(member.Receiver),
            CsElement element => Visit(element.Array).Concat(Visit(element.Index)),
            CsNewArray array => Visit(array.Size),
            CsNew creation => creation.Arguments.SelectMany(Visit),
            CsCall call => Visit(call.Target).Concat(call.Arguments.SelectMany(Visit)),
            CsCast cast => Visit(cast.Value),
            CsReference reference => Visit(reference.Value),
            CsUnary unary => Visit(unary.Value),
            CsBinary binary => Visit(binary.Left).Concat(Visit(binary.Right)),
            _ => throw new InvalidOperationException(expression.GetType().Name),
        };
        return children.Prepend(expression);
    }
}