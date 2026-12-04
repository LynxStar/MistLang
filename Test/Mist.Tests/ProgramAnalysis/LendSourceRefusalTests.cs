using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LendSourceRefusalTests
{
    private readonly UsesFragments f = new();

    [Theory]
    [InlineData("frozen parameter", "MIST0230")]
    [InlineData("borrowed parameter", null)]
    [InlineData("fresh construction", null)]
    public void AChainArgumentHasToGrantTheConstructorsParameterTier(string source, string? refused)
    {
        var box = f.F.Engine;
        var target = new Constructor(f.Gauge.Name, f.Gauge, [new Parameter("x", box, Tier("borrowed"))], default) { DeclaringType = f.Gauge };
        var given = Parameter("value", box, Tier(source == "frozen parameter" ? "frozen" : "borrowed"));
        var value = source == "fresh construction" ? (Expression)Fresh(box, offset: 37) : Ref(given, 37);
        var body = HandBuiltModel.Block();
        var constructor = new Constructor(f.Gauge.Name, f.Gauge, [given.Parameter!], default)
        {
            DeclaringType = f.Gauge,
            ChainedConstructor = target,
            ChainKind = ConstructorChainKind.This,
            Body = body,
        };
        constructor.ChainArgumentsList.Add(value);

        var diagnostics = f.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, f.F.Types, f.Gauge, constructor);

        if(refused is null)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            var diagnostic = Assert.Single(diagnostics);
            Assert.Equal(refused, diagnostic.Number.Value);
            Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
            Assert.Contains("borrowed parameter 'x'", diagnostic.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("borrowed")]
    [InlineData("frozen")]
    public void ATemporaryOwnedClassCanBeLentToACallButCannotStartALeaseLocal(string tier)
    {
        var box = f.F.Engine;
        var source = Fresh(box, offset: 37);
        var inspect = f.Static("Inspect", f.F.Int32, new Parameter("x", box, Tier(tier)));
        var loan = new LocalVariable("loan", box) { Ownership = Tier(tier).Ownership };

        Assert.Empty(Analyze(HandBuiltModel.Block(Run(Call(inspect, null, 0, source)))));

        var diagnostic = Assert.Single(Analyze(HandBuiltModel.Block(Declare(loan, source))));
        Assert.Equal("MIST0568", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("owned local")]
    [InlineData("borrowed parameter")]
    [InlineData("frozen parameter")]
    [InlineData("owned field of an owned parent")]
    [InlineData("inferred owner")]
    public void AStoredValueCanGrantALeaseOfTheSourceTier(string source)
    {
        var box = f.F.Engine;
        var tier = source == "frozen parameter" ? "frozen" : "borrowed";
        var initial = new List<Statement>();
        Expression value;

        switch(source)
        {
            case "borrowed parameter" or "frozen parameter":
                value = Ref(Parameter("x", box, Tier(tier)));
                break;
            case "owned field of an owned parent":
                var parent = new LocalVariable("parent", f.Gauge);
                initial.Add(Declare(parent, Fresh(f.Gauge)));
                value = Access(Ref(parent), f.Inner);
                break;
            default:
                var local = new LocalVariable("owned", box) { Ownership = source == "owned local" ? OwnershipKind.Owned : OwnershipKind.Unrestricted };
                initial.Add(Declare(local, Fresh(box)));
                value = Ref(local);
                break;
        }

        var alias = new LocalVariable("alias", box) { Ownership = Tier(tier).Ownership };
        initial.Add(Declare(alias, value));

        Assert.Empty(Analyze(HandBuiltModel.Block([.. initial])));
    }

    private IReadOnlyList<Diagnostic> Analyze(Block body)
    {
        return f.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. f.F.Types, f.Gauge]);
    }
}