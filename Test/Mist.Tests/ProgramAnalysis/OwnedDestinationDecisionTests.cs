using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnedDestinationDecisionTests
{
    private readonly UsesFragments f = new();

    [Theory]
    [InlineData("owned", false, true)]
    [InlineData("owned", true, false)]
    [InlineData("borrowed", false, false)]
    public void AChainArgumentIsJudgedByTheParameterItFills(string tier, bool extra, bool refused)
    {
        var box = f.F.Engine;
        var ext = Parameter("ext", box, Tier("borrowed"));
        var inner = new Parameter("inner", box, Tier(tier));
        var target = new Constructor(f.Gauge.Name, f.Gauge, [inner], default) { DeclaringType = f.Gauge };
        var body = HandBuiltModel.Block();
        var chain = new Constructor(f.Gauge.Name, f.Gauge, [ext.Parameter!], default)
        {
            DeclaringType = f.Gauge,
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = target,
            Body = body,
        };
        if(extra)
        {
            chain.ChainArgumentsList.Add(Fresh(box));
        }

        chain.ChainArgumentsList.Add(Ref(ext, 37));
        var findings = Analyze(chain);

        if(refused)
        {
            AssertLeaseMove(Assert.Single(findings), "to parameter 'inner'");
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("unmarked")]
    [InlineData("local")]
    [InlineData("pure")]
    public void AStoreIntoAnOwningFieldIsJudgedUnderAnyPurityPromise(string promise)
    {
        var box = f.F.Engine;
        var value = Parameter("ext", box, Tier("borrowed"));
        var field = new FieldReferenceExpression(HandBuiltModel.Node(), f.Inner);
        var body = HandBuiltModel.Block(Run(Store(field, Ref(value, 37))));
        var method = new Method("Keep", f.F.Int32, [value.Parameter!], new MemberModifiers
        {
            IsLocal = promise == "local",
            IsPure = promise == "pure",
        })
        {
            DeclaringType = f.Gauge,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = body,
        };

        AssertLeaseMove(Assert.Single(Analyze(method)), "in 'Inner'");
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("implicit-conversion")]
    [InlineData("cast")]
    [InlineData("as")]
    public void ATransparentConversionPreservesTheBorrowedHolderAtAnOwnedArgument(string wrapper)
    {
        var box = f.F.Engine;
        var source = Parameter("ext", box, Tier("borrowed"));
        var read = Ref(source, 37);
        Expression operand = wrapper switch
        {
            "implicit-conversion" => new ImplicitConversionExpression(read.Node, read, box, []),
            "cast" => new CastExpression(read.Node, read, box, [], box),
            "as" => new AsExpression(read.Node, read, box, AsConversionKind.Identity, null, box),
            _ => read,
        };
        var take = f.Static("Take", f.F.Int32, new Parameter("inner", box, Tier("owned")));
        var body = HandBuiltModel.Block(Run(Call(take, null, 0, operand)));
        var method = new Method("Keep", f.F.Int32, [source.Parameter!], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Gauge,
            Body = body,
        };

        AssertLeaseMove(Assert.Single(Analyze(method)), "to parameter 'inner'");
    }

    [Fact]
    public void ATupleElementThatOwnsItsValueCannotTakeALease()
    {
        var box = f.F.Engine;
        var ext = Parameter("ext", box, Tier("frozen"));
        var pair = new TupleType([box, box]);
        var values = new TupleLiteralExpression(HandBuiltModel.Node(), [Fresh(box), Ref(ext, 37)], [null, null], pair);
        var body = HandBuiltModel.Block(Declare(new LocalVariable("pair", pair), values));
        var method = new Method("Keep", f.F.Int32, [ext.Parameter!], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Gauge,
            Body = body,
        };

        AssertLeaseMove(Assert.Single(Analyze(method)), "in a tuple");
    }

    private IReadOnlyList<Diagnostic> Analyze(Method member)
    {
        return f.F.Model.Analyze(new OwnershipCheckAnalyzer(), member.Body!, [.. f.F.Types, f.Gauge], f.Gauge, member);
    }

    private static void AssertLeaseMove(Diagnostic diagnostic, string destination)
    {
        Assert.Equal("MIST0508", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
        Assert.Contains(destination, diagnostic.Message, StringComparison.Ordinal);
    }
}