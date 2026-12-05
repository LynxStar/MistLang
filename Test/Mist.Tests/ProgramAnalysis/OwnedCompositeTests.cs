using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnedCompositeTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly ClassType engine;
    private readonly ClassType builder;

    public OwnedCompositeTests()
    {
        engine = fragment.Class("Engine");
        engine.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        builder = fragment.Class("Builder");
    }

    [Fact]
    public void AWrittenUnionIsRefusedOnceWhereItIsWritten()
    {
        fragment.Built.Model.CompositeApplications.Record(CompositeKind.Union, [engine, builder], HandBuiltModel.Node(37));

        var diagnostic = Assert.Single(fragment.Run(new OwnedCompositeAnalyzer()));

        Assert.Equal("MIST0532", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
        Assert.Equal(
            "This union has owned value member 'Engine', so it is owned, and its member 'Builder' is an ordinary type, neither owned nor unchangeable. Every other member of an owned union or tuple must be an owned type, an unchangeable type, or a type parameter constrained 'owned', 'linear' or 'affine'.",
            diagnostic.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGenericAliasClosedByAnOwnedValueIsRefusedAtTheClosing(bool nested)
    {
        var alias = fragment.Alias("Maybe", builder);
        var t = DeclarationFragments.Parameter(alias, alias.Scope, "T");
        var union = new UnionType([t, builder]);
        var wrapper = fragment.Class("Wrapper<>");
        _ = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "Value");
        alias.AliasedType = nested ? new ConstructedType(wrapper, [union]) : union;
        fragment.Built.Model.ConstructorConstraintClosures.RecordType(alias, [engine], HandBuiltModel.Node(37));

        var diagnostic = Assert.Single(fragment.Run(new OwnedCompositeAnalyzer()));

        Assert.Equal("MIST0532", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AnAliasWhoseOwnBodyIsRefusedIsReportedAtItsClosings()
    {
        var alias = fragment.Alias("Pairing", builder);
        var t = DeclarationFragments.Parameter(alias, alias.Scope, "T");
        alias.AliasedType = new TupleType([engine, builder, t]);
        fragment.Built.Model.ConstructorConstraintClosures.RecordType(alias, [engine], HandBuiltModel.Node(37));

        Assert.Equal("MIST0532", Assert.Single(fragment.Run(new OwnedCompositeAnalyzer())).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATupleLiteralIsJudgedWhateverGaveItsType(bool targetTyped)
    {
        var tuple = new TupleLiteralExpression(
            HandBuiltModel.Node(37), [HandBuiltModel.Literal(engine), HandBuiltModel.Literal(builder)], [null, null], new TupleType([engine, builder]))
        {
            IsTargetTyped = targetTyped,
        };
        fragment.Root = tuple;

        var diagnostics = fragment.Run(new OwnedCompositeAnalyzer());

        Assert.Equal("MIST0532", Assert.Single(diagnostics).Number.Value);
    }

    [Fact]
    public void DistinctCompositesReachedAtOneInstantiationAreEachJudgedOnce()
    {
        var secondBuilder = fragment.Class("OtherBuilder");
        var carrier = fragment.Alias("Carrier", builder);
        var parameter = DeclarationFragments.Parameter(carrier, carrier.Scope, "T");
        carrier.AliasedType = new FunctionType(
            [new UnionType([parameter, builder]), new UnionType([parameter, secondBuilder])], builder, isPure: false);
        var registry = fragment.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(carrier, [engine], HandBuiltModel.Node(42));
        registry.RecordType(carrier, [engine], HandBuiltModel.Node(37));

        var diagnostics = fragment.Run(new OwnedCompositeAnalyzer());

        Assert.Equal(2, diagnostics.Count);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal("MIST0532", diagnostic.Number.Value);
            Assert.Equal(38, diagnostic.Position().Start.Column);
        });
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("'Builder'", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("'OtherBuilder'", StringComparison.Ordinal));
    }

    [Fact]
    public void EachWrittenCopyOfOneClosedCompositeIsRefusedWhereItIsWritten()
    {
        var applications = fragment.Built.Model.CompositeApplications;
        applications.Record(CompositeKind.Union, [engine, builder], HandBuiltModel.Node(37));
        applications.Record(CompositeKind.Union, [engine, builder], HandBuiltModel.Node(57));

        var diagnostics = fragment.Run(new OwnedCompositeAnalyzer());

        Assert.Equal([38, 58], diagnostics.Select(diagnostic => diagnostic.Position().Start.Column).Order());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGenericAliasClosedByAnOwnedConstrainedParameterIsRefusedAtTheClosing(bool constrained)
    {
        var alias = fragment.Alias("Choice", builder);
        var slot = DeclarationFragments.Parameter(alias, alias.Scope, "X");
        alias.AliasedType = new UnionType([slot, builder]);
        var holder = fragment.Class("Holder");
        var t = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        if(constrained)
        {
            t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        }

        fragment.Built.Model.ConstructorConstraintClosures.RecordType(alias, [t], HandBuiltModel.Node(37));

        var diagnostics = fragment.Run(new OwnedCompositeAnalyzer());

        if(!constrained)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("MIST0532", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AClosingOutsideTheSourceDoesNotClaimTheInstantiationFromTheUsersClosing()
    {
        var alias = fragment.Alias("Maybe", builder);
        var t = DeclarationFragments.Parameter(alias, alias.Scope, "T");
        alias.AliasedType = new UnionType([t, builder]);
        var registry = fragment.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(alias, [engine], HandBuiltModel.Node(0, "a-library.mist"));
        registry.RecordType(alias, [engine], HandBuiltModel.Node(37));

        var diagnostic = Assert.Single(fragment.Run(new OwnedCompositeAnalyzer()));

        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void ATupleLiteralDoesNotRefuseAClosedCompositeNestedInItsMembersAgain()
    {
        var alias = fragment.Alias("Two", builder);
        alias.AliasedType = new TupleType([DeclarationFragments.Parameter(alias, alias.Scope, "A"), builder]);
        var wrapper = fragment.Class("Wrapper<>");
        _ = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "Value");
        fragment.Built.Model.ConstructorConstraintClosures.RecordType(alias, [engine], HandBuiltModel.Node(15));
        IMistType plain = fragment.Class("Plain");
        IMistType wrapped = new ConstructedType(wrapper, [new ConstructedType(alias, [engine])]);
        fragment.Root = HandBuiltModel.Block(
            new ExpressionStatement(new TupleLiteralExpression(HandBuiltModel.Node(37),
                [HandBuiltModel.Literal(plain, offset: 38), HandBuiltModel.Literal(wrapped, offset: 40)], [null, null], new TupleType([plain, wrapped]))),
            new ExpressionStatement(new TupleLiteralExpression(HandBuiltModel.Node(57),
                [HandBuiltModel.Literal(plain, offset: 58), HandBuiltModel.Literal(wrapped, offset: 60)], [null, null], new TupleType([plain, wrapped]))));

        var diagnostic = Assert.Single(fragment.Run(new OwnedCompositeAnalyzer()));

        Assert.Equal(16, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AnOpenClosingOfAnAliasWhoseOwnBodyIsRefusedWhereWrittenIsNotRefusedAgain()
    {
        var alias = fragment.Alias("Bad", builder);
        var x = DeclarationFragments.Parameter(alias, alias.Scope, "X");
        alias.AliasedType = new TupleType([engine, builder, x]);
        fragment.Built.Model.CompositeApplications.Record(CompositeKind.Tuple, [engine, builder, x], HandBuiltModel.Node(11));
        var holder = fragment.Class("Holder<>");
        var t = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        fragment.Built.Model.ConstructorConstraintClosures.RecordType(alias, [t], HandBuiltModel.Node(37));

        var diagnostic = Assert.Single(fragment.Run(new OwnedCompositeAnalyzer()));

        Assert.Equal(12, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AnOrdinaryCompositeIsAdmitted()
    {
        IMistType plain = fragment.Class("Plain");
        fragment.Built.Model.CompositeApplications.Record(CompositeKind.Tuple, [plain, builder], HandBuiltModel.Node(37));

        Assert.Empty(fragment.Run(new OwnedCompositeAnalyzer()));
    }
}