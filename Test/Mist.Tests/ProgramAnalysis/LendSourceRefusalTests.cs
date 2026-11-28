using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LendSourceRefusalTests
{
    private readonly LendFragments f = new();

    [Theory]
    [InlineData("frozen parameter", "borrowed", false, "frozen x")]
    [InlineData("frozen parameter", "borrowed", true, "frozen x")]
    [InlineData("readonly ref parameter", "frozen", false, "readonly ref x")]
    [InlineData("readonly ref parameter", "frozen", true, "readonly ref x")]
    [InlineData("field of a frozen parameter", "borrowed", false, "frozen field 'p.In'")]
    [InlineData("field of a readonly ref parameter", "frozen", true, "readonly ref field 'p.In'")]
    public void ASourceThatDoesNotHoldTheAccessCannotLendIt(string program, string tier, bool argument, string source)
    {
        var (statements, owner, member) = Lend(program, tier, argument);

        var diagnostic = Assert.Single(f.Analyze(new TierAnalyzer(), HandBuiltModel.Block([.. statements]), owner, member));

        Assert.Equal("MIST0230", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains($"Cannot lend {source} to {tier} {(argument ? "parameter" : "local")}", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("frozen parameter re-lent", "frozen y")]
    [InlineData("borrowed parameter re-lent", null)]
    [InlineData("fresh construction", null)]
    public void AChainArgumentIsLentOnlyFromAnExclusiveSource(string source, string? refused)
    {
        var w = HandBuiltModel.Class("W");
        var target = new Constructor("W", w, [new Parameter("x", f.Box, Tier("borrowed"))], default) { DeclaringType = w };
        var y = Parameter("y", f.Box, Tier(source.StartsWith("frozen", StringComparison.Ordinal) ? "frozen" : "borrowed"));
        Expression argument = source == "fresh construction" ? Fresh(f.Box) : Ref(y, 37);

        var diagnostics = f.Analyze(new TierAnalyzer(), argument, w, Chained(HandBuiltModel.Class("W2"), target, [y], argument));

        if(refused is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("MIST0230", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains($"Cannot lend {refused} to borrowed parameter 'x'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("owned local")]
    [InlineData("borrowed parameter re-lent")]
    [InlineData("frozen parameter re-lent")]
    [InlineData("owned field of an owned parent")]
    [InlineData("fresh construction")]
    [InlineData("call returning owned")]
    [InlineData("inferred owned local")]
    public void AnExclusiveSourceIsStillLent(string source)
    {
        var tier = source.StartsWith("frozen", StringComparison.Ordinal) ? "frozen" : "borrowed";
        var statements = new List<Statement>();
        Expression value;
        switch(source)
        {
            case "owned local":
                var b = new LocalVariable("b", f.Box) { Ownership = OwnershipKind.Owned };
                statements.Add(Declare(b, Fresh(f.Box)));
                value = Ref(b);
                break;
            case "borrowed parameter re-lent" or "frozen parameter re-lent":
                value = Ref(Parameter("x", f.Box, Tier(tier)));
                break;
            case "owned field of an owned parent":
                var p = new LocalVariable("p", f.Holder) { Ownership = OwnershipKind.Owned };
                statements.Add(Declare(p, Fresh(f.Holder)));
                value = Access(Ref(p), f.Kept);
                break;
            case "fresh construction":
                value = Fresh(f.Box);
                break;
            case "call returning owned":
                value = Call(new Method("Make", f.Box, [], new MemberModifiers { IsStatic = true }) { ReturnOwnership = OwnershipKind.Owned });
                break;
            default:
                var s = new LocalVariable("s", f.Box) { InfersOwnership = true };
                statements.Add(Declare(s, Fresh(f.Box)));
                value = Ref(s);
                break;
        }

        statements.Add(Declare(new LocalVariable("o", f.Box) { Ownership = tier == "frozen" ? OwnershipKind.Frozen : OwnershipKind.Borrowed }, value));

        Assert.Empty(f.Analyze(new TierAnalyzer(), HandBuiltModel.Block([.. statements])));
    }

    [Theory]
    [InlineData("T6")]
    [InlineData("T7")]
    [InlineData("frozen parameter")]
    [InlineData("readonly ref parameter")]
    public void AnySourceCanBeLentReadonlyRef(string program)
    {
        var (statements, owner, member) = Lend(program, "readonly ref", argument: true);

        Assert.Empty(f.Analyze(new TierAnalyzer(), HandBuiltModel.Block([.. statements]), owner, member));
    }

    private (List<Statement> Statements, MistType? Owner, object? Member) Lend(string program, string tier, bool argument)
    {
        var statements = new List<Statement>();
        MistType? owner = null;
        object? member = null;
        Expression source;
        switch(program)
        {
            case "frozen parameter" or "readonly ref parameter":
                source = Ref(Parameter("x", f.Box, Tier(program[..^" parameter".Length])), 37);
                break;
            case "field of a frozen parameter" or "field of a readonly ref parameter":
                source = Access(Ref(Parameter("p", f.Holder, Tier(program["field of a ".Length..^" parameter".Length]))), f.In, 37);
                break;
            case "T6":
                owner = f.Holder;
                member = new Method("M", f.Model.Type("Void"), [], default) { DeclaringType = f.Holder };
                source = Access(new ThisExpression(HandBuiltModel.Node(), f.Holder), f.In, 37);
                break;
            case "T7":
                var p = new LocalVariable("p", f.Holder) { Ownership = OwnershipKind.Owned };
                statements.Add(Declare(p, Fresh(f.Holder)));
                source = Access(Ref(p), f.In, 37);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(program));
        }

        statements.Add(argument
            ? Run(Call(Use(tier, source.Type), null, 0, source))
            : Declare(new LocalVariable("o", source.Type) { Ownership = tier == "frozen" ? OwnershipKind.Frozen : OwnershipKind.Borrowed }, source));
        return (statements, owner, member);
    }

    private Method Use(string tier, IMistType? type = null)
    {
        var parameter = new Parameter("x", type ?? f.Box, Tier(tier)) { DeclarationNode = DeclarationFragments.At<ParameterNode>() };
        return new Method("Use", f.Model.Type("Void"), [parameter], new MemberModifiers { IsStatic = true });
    }
}