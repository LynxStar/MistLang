using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class BareRefRefusalTests
{
    private readonly LendFragments f = new();

    [Theory]
    [InlineData("B1", "owned binding 'b'", "x")]
    [InlineData("B4", "owned binding 'b'", "x")]
    [InlineData("B5", "owned binding 'b'", "value")]
    [InlineData("B6", "owned field 'p.Kept'", "x")]
    [InlineData("B7", "owned field 'p.Kept'", "x")]
    [InlineData("B8", "owned field 'q.In'", "x")]
    [InlineData("B9", "owned field 'Kept'", "x")]
    public void AnOwnedBindingOrOwnedFieldPassedByBareRefIsRefusedAtTheArgument(string program, string passed, string parameter)
    {
        var (body, owner, member) = Program(program);

        var diagnostic = Assert.Single(f.Analyze(new TierAnalyzer(), body, owner, member));

        Assert.Equal("MIST0509", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains($"Cannot pass {passed} to bare ref parameter '{parameter}': a bare 'ref' carries no ownership", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("borrowed")]
    [InlineData("frozen")]
    public void ALeasePassedByBareRefToADotNetMemberIsRefusedAtTheArgument(string tier)
    {
        var body = HandBuiltModel.Block(Native("Swap", Ref(Parameter("x", f.Box, Tier(tier)), 37)));

        var diagnostic = Assert.Single(f.Analyze(new TierAnalyzer(), body));

        Assert.Equal("MIST0509", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("Cannot pass lease 'x' to bare ref parameter 'x': a bare 'ref' carries no ownership", diagnostic.Message, StringComparison.Ordinal);
        Assert.EndsWith(TierAnalyzer.BareRefRemedy(foreign: true, "lease", tier == "frozen"), diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwnedParameterPassedByBareRefToAChainedConstructorIsRefused()
    {
        var w = HandBuiltModel.Class("W");
        var target = new Constructor("W", w, [new Parameter("x", f.Box, Tier("ref"))], new MemberModifiers { IsClrProjected = true }) { DeclaringType = w };
        var y = Parameter("y", f.Box, Tier("owned"));
        var argument = Ref(y, 37);

        var diagnostic = Assert.Single(f.Analyze(new TierAnalyzer(), argument, w, Chained(HandBuiltModel.Class("W2"), target, [y], argument)));

        Assert.Equal("MIST0509", diagnostic.Number.Value);
        Assert.Contains("Cannot pass owned binding 'y' to bare ref parameter 'x'", diagnostic.Message, StringComparison.Ordinal);
        Assert.EndsWith(TierAnalyzer.BareRefRemedy(foreign: true, "owned binding"), diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheAdviceForAnOwnedValuePassedByBareRefIsWhatItsCalleeCanTake(bool foreign)
    {
        var b = new LocalVariable("b", f.Box) { Ownership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(Declare(b, Fresh(f.Box)), Pass("Keep", "ref", Ref(b, 37), native: foreign));

        var diagnostic = Assert.Single(f.Analyze(new TierAnalyzer(), body));

        Assert.Equal("MIST0509", diagnostic.Number.Value);
        Assert.EndsWith(TierAnalyzer.BareRefRemedy(foreign, "owned binding"), diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("owned", "Constrain 'T' 'owned' and lend it as 'borrowed' to change it in place or as 'borrowed ref' to let the callee replace it, or pass it to an 'owned' parameter and take the replacement from an 'owned' return.")]
    [InlineData("borrowed", "A lease has no location to lend, so constrain 'T' 'owned' and lend it as 'borrowed' to change it in place or as 'frozen' to read it.")]
    [InlineData("frozen", "A frozen lease has no location to lend, so constrain 'T' 'owned' and lend it as 'frozen'.")]
    public void AValuePassedByBareRefToAGenericMistParameterIsAdvisedItsConstraintAndItsOwnTier(string tier, string remedy)
    {
        var generic = HandBuiltModel.Class("Generic");
        var parameter = new Parameter("x", DeclarationFragments.Parameter(generic, generic.Scope, "T"), Tier("ref"));
        var keep = new Method("Keep", f.Model.Type("Void"), [parameter], new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block(Run(Call(keep, null, 0, Ref(Parameter("b", f.Box, Tier(tier)), 37))));

        var diagnostic = Assert.Single(f.Analyze(new TierAnalyzer(), body));

        Assert.Equal("MIST0509", diagnostic.Number.Value);
        Assert.EndsWith(remedy, diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("owned value that cannot change")]
    [InlineData("owned binding lent borrowed")]
    [InlineData("unrestricted local")]
    [InlineData("owned binding by readonly ref")]
    public void WhatIsNeitherAnOwnedBindingNorAnOwnedFieldThatCanChangeIsStillPassed(string program)
    {
        var (body, owner, member) = Program(program);

        Assert.Empty(f.Analyze(new TierAnalyzer(), body, owner, member));
    }

    private (Block Body, MistType? Owner, object? Member) Program(string program)
    {
        var b = new LocalVariable("b", f.Box) { Ownership = OwnershipKind.Owned };
        var p = new LocalVariable("p", f.Holder) { Ownership = OwnershipKind.Owned };
        Statement[] declareB = [Declare(b, Fresh(f.Box))];
        Statement[] declareP = [Declare(p, Fresh(f.Holder))];
        switch(program)
        {
            case "B1":
                return (HandBuiltModel.Block([.. declareB, Native("Keep", Ref(b, 37))]), null, null);
            case "B4":
                return (HandBuiltModel.Block(Native("Keep", Ref(Parameter("b", f.Box, Tier("owned")), 37))), null, null);
            case "B5":
                var tryGet = new Method("TryGetValue", f.Model.Type("Boolean"), [new Parameter("key", f.Model.Type("String")), new Parameter("value", f.Box, Tier("out"))], new MemberModifiers { IsStatic = true, IsClrProjected = true });
                return (HandBuiltModel.Block([.. declareB, Run(Call(tryGet, null, 0, HandBuiltModel.Literal(f.Model.Type("String"), "k"), Ref(b, 37)))]), null, null);
            case "B6":
                return (HandBuiltModel.Block([.. declareP, Native("Keep", Access(Ref(p), f.Kept, 37))]), null, null);
            case "B7":
                return (HandBuiltModel.Block([.. declareP, Native("Replace", Access(Ref(p), f.Kept, 37))]), null, null);
            case "B8":
                var type = HandBuiltModel.Class("Q");
                type.Modifiers = DeclarationFragments.Public with { IsOwned = true };
                var q = new LocalVariable("q", type) { Ownership = OwnershipKind.Owned };
                return (HandBuiltModel.Block(Declare(q, Fresh(type)), Native("Keep", Access(Ref(q), Member(type, "In", f.Box), 37))), null, null);
            case "B9":
                var leak = new Method("Leak", f.Model.Type("Void"), [], default) { DeclaringType = f.Holder };
                return (HandBuiltModel.Block(Native("Keep", new FieldReferenceExpression(HandBuiltModel.Node(37), f.Kept))), f.Holder, leak);
            case "owned value that cannot change":
                var integer = new StructType("Int32", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true, IsOwned = true, IsReadonly = true } };
                var n = new LocalVariable("n", integer) { Ownership = OwnershipKind.Owned };
                return (HandBuiltModel.Block(Declare(n, HandBuiltModel.Literal(n.Type)), Pass("Bump", "ref", Ref(n))), null, null);
            case "owned binding lent borrowed":
                return (HandBuiltModel.Block([.. declareB, Pass("Set", "borrowed", Ref(b))]), null, null);
            case "unrestricted local":
                var u = new LocalVariable("u", f.Hook);
                return (HandBuiltModel.Block(Declare(u, Fresh(f.Hook)), Pass("Keep", "ref", Ref(u))), null, null);
            default:
                return (HandBuiltModel.Block([.. declareB, Pass("Peek", "readonly ref", Ref(b))]), null, null);
        }
    }

    private ExpressionStatement Pass(string name, string tier, Expression argument, bool native = false)
    {
        var parameter = new Parameter("x", argument.Type, Tier(tier));
        var method = new Method(name, f.Model.Type("Void"), [parameter], new MemberModifiers { IsStatic = true, IsClrProjected = native });
        return Run(Call(method, null, 0, argument));
    }

    private ExpressionStatement Native(string name, Expression argument)
    {
        return Pass(name, "ref", argument, native: true);
    }
}