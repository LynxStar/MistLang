using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class QueriedLambdaLifetimeTests
{
    private readonly LifetimeFragments f = new();
    private readonly LocalVariable item;
    private readonly AbstractType query = Sequence("System.Linq", "IQueryable");
    private readonly AbstractType sequence = Sequence("System.Collections.Generic", "IEnumerable");

    public QueriedLambdaLifetimeTests()
    {
        item = f.Local("item", f.Shared);
    }

    [Theory]
    [InlineData("query", "None")]
    [InlineData("optional", "None")]
    [InlineData("chained", "None")]
    [InlineData("selected", "None")]
    [InlineData("bound", "None")]
    [InlineData("sequence", "AtExit")]
    [InlineData("listed", "AtExit")]
    [InlineData("cast", "AtExit")]
    public void OnlyALambdaAnOrdinaryCallRunsReleasesItsParameter(string source, string release)
    {
        var call = Call("Any", source switch
        {
            "query" => Source(query),
            "optional" => Source(f.Optional(query)),
            "chained" => Call("Where", Source(query), Lambda(f.Local("other", f.Shared)), sequence),
            "selected" => new CoalesceExpression(HandBuiltModel.Node(), Source(f.Optional(sequence)), Source(query), sequence),
            "bound" => Ref(new LocalVariable("source", sequence) { IsPatternBound = true }),
            "listed" => Call("ToList", Source(query), null, sequence),
            "cast" => new CastExpression(HandBuiltModel.Node(), Source(query), sequence, [], sequence),
            _ => Source(sequence),
        }, Lambda(item), f.Boolean);

        Assert.Equal(release, Release(call));
    }

    [Fact]
    public void AnOperatorOnlySequencesHaveRunsItsLambda()
    {
        Assert.Equal("AtExit", Release(Call("ToDictionary", Source(query), Lambda(item), f.Boolean)));
    }

    [Fact]
    public void ALambdaInsideAQueryIsPartOfItsTree()
    {
        var inner = Call("Any", Source(sequence), Lambda(item), f.Boolean);

        Assert.Equal("None", Release(Call("Where", Source(query), Lambda(f.Local("outer", f.Shared), inner), sequence)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AQueryOutsideAnyBodyKeepsItsLambdaAnExpression(bool queried)
    {
        var writer = new CSharpWriter();

        BodyEmitter.EmitExpression(Call("Any", Source(queried ? query : sequence), Lambda(item), f.Boolean), writer, new DiagnosticBag());

        Assert.Equal(!queried, writer.ToString().Contains("finally", StringComparison.Ordinal));
    }

    private string Release(Expression call)
    {
        return LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(call))).ReleaseOf(item).ToString();
    }

    private LambdaExpression Lambda(LocalVariable parameter, Expression? result = null)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [parameter], result ?? f.Condition(), null, false, new FunctionType([parameter.Type], f.Boolean));
    }

    private static LocalReferenceExpression Source(IMistType type)
    {
        return Ref(new LocalVariable("source", type));
    }

    private static InvocationExpression Call(string name, Expression source, LambdaExpression? lambda, IMistType result)
    {
        Expression[] arguments = lambda is null ? [] : [lambda];
        var method = new Method(name, result, [.. arguments.Select(argument => new Parameter("selector", argument.Type))], default)
        {
            DeclaringBlock = new ExtensionBlock("source", "System.Linq", new Scope(null), null) { ResolvedReceiverType = source.Type },
        };
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), source, name, result), arguments, result, method, [.. arguments.Select(argument => argument.Type)]);
    }

    private static AbstractType Sequence(string space, string name)
    {
        return new AbstractType(name, space, new Scope(null), null, null);
    }
}