using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class LambdaSelectionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void NaturalTypeRequiresASuccessfulReadingAndResult(bool failed, bool errorResult, bool accepted)
    {
        var built = new HandBuiltModel();
        var signature = new FunctionType([], errorResult ? ErrorType.Instance : built.Type("Int32"), isPure: true);

        Assert.Same(accepted ? signature : null, LambdaSelection.Natural(failed, signature, ErrorType.Instance));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void UnresolvedArmsAreReadThroughNestedUnionsButNotFunctionResults(bool unresolved)
    {
        var built = new HandBuiltModel();
        var signature = new FunctionType([], ErrorType.Instance);
        IMistType leaf = unresolved ? ErrorType.Instance : built.Type("Boolean");
        var target = new UnionType([signature, new UnionType([built.Type("String"), leaf])]);

        Assert.Equal(unresolved, LambdaTargets.Unresolved(target, ErrorType.Instance));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("() => read()", true, true)]
    [InlineData("() => read()", false, false)]
    [InlineData("() => read() + 1", true, false)]
    public void OnlyTheReturnedCallCanRetainItsTask(string source, bool retain, bool taskResult)
    {
        var f = new BindingFragments();
        var task = f.Built.Type("Task<>");
        var parameter = new TypeParameter("T", 0, task.Scope, task);
        task.TypeParametersList.Add(parameter);
        task.MethodsList.Add(new Method("Drop", parameter, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task });
        f.Register(task);
        var integer = f.Built.Type("Int32");
        var pending = f.Built.Interner.GetOrCreateConstructedType(task, [integer]);
        _ = f.Local("read", new FunctionType([], pending));
        var lambda = new UnboundLambdaExpression(ParsedSyntax.Parse(source, MistParser.WithPositions.ParseLambdaExpression));
        var trials = new LambdaTrials(f.Binding, f.Builder, retain);

        Assert.Same(taskResult ? pending : integer, trials.ResultType(lambda, []));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("opposite", 0)]
    [InlineData("same", -1)]
    [InlineData("nonliteral", null)]
    [InlineData("equivalent", null)]
    [InlineData("discard", 1)]
    public void TupleReturnsDistinguishConflictFromOrdinaryRanking(string scenario, int? expected)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var left = f.Built.Interner.GetOrCreateTupleType([integer, integer]);
        var right = f.Built.Interner.GetOrCreateTupleType([text, text]);
        var node = ParsedSyntax.Parse("() => (1, 1)", MistParser.WithPositions.ParseLambdaExpression);
        var number = new LiteralExpression(node, 1, integer);
        var word = new LiteralExpression(node, "x", text);
        var first = new TupleLiteralExpression(node, [number, number], [null, null], left);
        Expression second = scenario switch
        {
            "opposite" => new TupleLiteralExpression(node, [word, word], [null, null], right),
            "nonliteral" => number,
            _ => first,
        };
        var body = new Block(new BlockNode())
        {
            Statements = [new ReturnStatement(first, null), new ReturnStatement(second, null)],
        };
        var lambda = new LambdaExpression(node, [], null, body, false, new FunctionType([], left));
        var trials = new LambdaTrials(f.Binding, f.Builder);

        Assert.Equal(expected, LambdaTupleOrder.Compare(lambda,
            scenario == "discard" ? f.Built.Type("Void") : left,
            scenario is "equivalent" or "discard" ? left : right, trials));
    }
}