using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record LoanSources(
    Func<Expression, IEnumerable<Expression>> Fresh,
    Func<Expression, IEnumerable<Expression>> Lent,
    Func<Expression, IEnumerable<Expression>> Initializing,
    Func<Expression, IEnumerable<Expression>> InitializerReceivers);

internal sealed class BodyLoans(Block body, TypeSubstitution closing, CloneDerivation clones, LoanSources? sources)
{
    private readonly Dictionary<Expression, LoanScope> loans = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> lent = new(ReferenceEqualityComparer.Instance);
    private bool indexed;

    public LoanScope At(Expression root)
    {
        Index();
        return loans.TryGetValue(root, out var scope) ? scope : new([], []);
    }

    public bool Lends(object? value)
    {
        Index();
        return value is Expression expression && lent.Contains(expression);
    }

    private void Index()
    {
        if(indexed || sources is null)
        {
            return;
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            switch(node)
            {
                case ForStatement loop:
                    Add(loop.Condition, repeated: true);
                    Add(loop.Iterator, repeated: true);
                    break;
                case WhileStatement loop:
                    Add(loop.Condition, repeated: true);
                    break;
                case LocalDeclarationStatement declaration:
                    Add(declaration.Initializer, initializer: true);
                    break;
                case WithBlockStatement scope:
                    Add(scope.Value, initializer: true);
                    break;
                case ExpressionStatement statement:
                    Add(statement.Expression);
                    break;
                case IfStatement branch:
                    Add(branch.Condition);
                    break;
                case ReturnStatement returned:
                    Add(returned.Value);
                    break;
                case LambdaExpression lambda:
                    Add(lambda.Result);
                    break;
                case AsyncExpression { IsLift: true } started:
                    Add(started.Operand);
                    break;
            }
        }

        indexed = true;
    }

    private void Add(Expression? root, bool repeated = false, bool initializer = false)
    {
        if(root is null || loans.ContainsKey(root))
        {
            return;
        }

        var fresh = sources!.Fresh(root);
        var scope = repeated ? [] : fresh;
        if(initializer)
        {
            scope = scope.Concat(sources.Initializing(root).Except(sources.InitializerReceivers(root)));
        }

        var evaluation = sources.Lent(root).Concat(repeated ? fresh : []);
        var carriers = BodyWalker.DescendantsAndSelf(root).OfType<IsPatternExpression>()
            .Where(test => ResultPatterns.Matched(test.Scrutinee) is not null
                && BodyWalker.DescendantsAndSelf(test.Pattern).OfType<Pattern>().Any(pattern => pattern.Binding is not null))
            .Select(test => ResultTransfers.Source(test.Scrutinee)).OfType<Expression>();
        scope = scope.Concat(evaluation.Intersect(carriers));
        var held = scope.Where(Owes).Distinct().ToArray();
        var brief = evaluation.Where(Owes).Except(held).ToArray();
        loans.Add(root, new(held, brief));
        lent.UnionWith(held);
        lent.UnionWith(brief);
    }

    private bool Owes(Expression value)
    {
        var type = closing.Apply(value.Type, interner: null);
        return ValueEndings.IsOwned(type, clones) && ValueEndings.OwesRelease(type);
    }
}