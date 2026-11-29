using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class InferredLoanTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AScopedInferredBorrowPreservesTheSourceAndOwnsNoCleanup()
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = Inferred("alias");
        var body = HandBuiltModel.Block(Declare(original, f.New(1)),
            HandBuiltModel.Block(Declare(alias, Ref(original)), Run(f.Call(Lend(OwnershipKind.Borrowed), Ref(alias)))), Run(Ref(original)));

        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(body).Of(alias));
        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
        Assert.Equal(LifetimeRelease.None, LocalLifetimes.Plan(body).ReleaseOf(alias));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TransitiveAndSelectedAliasesCannotEscalateSourceRights(bool view)
    {
        var input = Input(f.Token, view ? OwnershipKind.Unrestricted : OwnershipKind.Frozen);
        var first = Inferred("first");
        var second = Inferred("second");
        var mutate = new Method("Mutate", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Borrowed };
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), Ref(second), mutate.Name, f.Void);
        var call = new InvocationExpression(HandBuiltModel.Node(), receiver, [], f.Void, mutate, []);
        var body = HandBuiltModel.Block(Declare(first, Ref(input)), Declare(second, f.Selected("switch", Ref(first), Ref(input))), Run(call));

        Assert.Equal("MIST0569", Assert.Single(f.Model.Analyze(new TierInferenceAnalyzer(), body)).Number.Value);
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    [Fact]
    public void AConsumingUseOfAnAliasWhoseSourceIsUsedLaterIsRefusedAsALeaseAndAsAUseAfterMove()
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = Inferred("alias");
        var body = HandBuiltModel.Block(Declare(original, f.New(1)),
            HandBuiltModel.Block(Declare(alias, Ref(original)), Run(f.Call(f.Take, Ref(alias)))), Run(Ref(original)));

        Assert.True(LocalOwnership.For(body).Failed(alias));
        Assert.Equal("MIST0264", Assert.Single(f.Model.Analyze(new TierInferenceAnalyzer(), body)).Number.Value);
        Assert.Equal("MIST0227", Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), body)).Number.Value);
    }

    [Theory]
    [InlineData(false, ThisTier.Borrowed, new string[0], new string[0])]
    [InlineData(true, ThisTier.Owned, new[] { "MIST0264" }, new[] { "MIST0227" })]
    public void AnAliasOfARefLocalIsJudgedAsAnAliasOfWhatTheRefLocalNames(bool consumes, ThisTier tier, string[] reported, string[] flow)
    {
        foreach(var throughRef in new[] { false, true })
        {
            var original = f.Local("original", ownership: OwnershipKind.Owned);
            var alias = Inferred("alias");
            var named = new LocalVariable("r", original.Type) { IsRef = true, Referent = Ref(original) };
            Statement[] aliased = [Declare(alias, Ref(throughRef ? named : original)), Run(f.Call(consumes ? f.Take : Lend(OwnershipKind.Borrowed), Ref(alias)))];
            var body = HandBuiltModel.Block([Declare(original, f.New(1)), .. throughRef ? [Declare(named, Ref(original))] : Array.Empty<Statement>(),
                HandBuiltModel.Block(aliased), Run(Ref(original))]);

            Assert.Equal(tier, LocalOwnership.For(body).Of(alias));
            Assert.Equal(reported, f.Model.Analyze(new TierInferenceAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
            Assert.Equal(consumes && throughRef ? ["MIST0229", .. flow] : flow, f.Model.Analyze(new OwnershipAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
        }
    }

    [Theory]
    [InlineData(true, new[] { "MIST0227" })]
    [InlineData(false, new string[0])]
    public void AMoveThroughARefLocalOfAnOwnedLocalMovesTheOwner(bool readAfter, string[] reported)
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var named = new LocalVariable("r", original.Type) { IsRef = true, Referent = Ref(original) };
        var body = HandBuiltModel.Block([Declare(original, f.New(1)), Declare(named, Ref(original)), Run(f.Call(f.Take, Ref(named))), .. readAfter ? new[] { Run(Ref(original)) } : []]);

        Assert.Equal(reported, f.Model.Analyze(new OwnershipAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void AConsumingUseOfAnAliasWhoseSourceIsNotUsedAgainMovesTheSource()
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = Inferred("alias");
        var body = HandBuiltModel.Block(Declare(original, f.New(1)), Declare(alias, Ref(original)), Run(f.Call(f.Take, Ref(alias))), Run(Ref(alias)));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(alias));
        Assert.Equal("MIST0227", Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), body)).Number.Value);
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    public void FreshInferredOwnersCanLend(OwnershipKind ownership)
    {
        var local = Inferred("local");
        var body = HandBuiltModel.Block(Declare(local, f.New(1)), Run(f.Call(Lend(ownership), Ref(local))));
        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(local));
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    [Fact]
    public void ExplicitOwnedAnnotationKeepsItsMove()
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = f.Local("alias", ownership: OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(original, f.New(1)), HandBuiltModel.Block(Declare(alias, Ref(original))), Run(Ref(original)));
        Assert.Contains(f.Model.Analyze(new OwnershipAnalyzer(), body), diagnostic => diagnostic.Number.Value == "MIST0227");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ForwardedLoansEndAtTheirLexicalScopes(bool loop)
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var first = Inferred("first");
        var second = Inferred("second");
        var inner = HandBuiltModel.Block(Declare(second, Ref(first)), Run(f.Call(Lend(OwnershipKind.Borrowed), Ref(second))));
        var lease = HandBuiltModel.Block(Declare(first, Ref(original)), inner, Run(f.Call(Lend(OwnershipKind.Borrowed), Ref(first))));
        var body = HandBuiltModel.Block(Declare(original, f.New(1)), loop ? f.While(lease) : lease, Run(Ref(original)));
        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(body).Of(first));
        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(body).Of(second));
        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    [Fact]
    public void OverlappingMutableDemandsHaveNoValidLoanAssignment()
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = Inferred("alias");
        var body = HandBuiltModel.Block(Declare(original, f.New(1)), Declare(alias, Ref(original)),
            Run(f.Call(Lend(OwnershipKind.Borrowed), Ref(alias))), Run(Ref(original)));
        Assert.Equal("MIST0569", Assert.Single(f.Model.Analyze(new TierInferenceAnalyzer(), body)).Number.Value);
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    [Fact]
    public void AReadonlyRefInputAssignedToAFreshInferredOwnerIsRefusedAsItsValue()
    {
        var input = Input(f.Token, OwnershipKind.Unrestricted);
        var alias = Inferred("alias");
        var body = HandBuiltModel.Block(Declare(alias, f.New(1)), Run(Assign(alias, Ref(input))),
            Run(f.Call(Lend(OwnershipKind.Borrowed), Ref(alias))));
        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(alias));
        Assert.Equal("MIST0264", Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), body)).Number.Value);
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    [Fact]
    public void LendingThroughAliasesConstrainsAFreshOrdinarySourceToOwn()
    {
        var account = HandBuiltModel.OwnedClass("Account");
        var original = new LocalVariable("original", account) { InfersOwnership = true };
        var alias = new LocalVariable("alias", account) { InfersOwnership = true };
        var inspect = new Method("Inspect", f.Void, [Owned("value", account, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block(Declare(original, Fresh(account)),
            HandBuiltModel.Block(Declare(alias, Ref(original)), Run(f.Call(inspect, Ref(alias)))), Run(Ref(original)));
        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(original));
        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(body).Of(alias));
        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    public void ExplicitLoansCannotAcquireRightsFromAReadonlyRefInput(OwnershipKind ownership)
    {
        var account = HandBuiltModel.OwnedClass("Account");
        var input = Input(account, OwnershipKind.Unrestricted);
        var alias = new LocalVariable("alias", account) { Ownership = ownership };
        var body = HandBuiltModel.Block(Declare(alias, Ref(input)));
        Assert.Equal("MIST0230", Assert.Single(f.Model.Analyze(new TierAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void AReadonlyViewAllowsTheSourceToMutateWithoutAcquiringMutableRights()
    {
        var account = HandBuiltModel.OwnedClass("Account");
        var original = new LocalVariable("original", account) { Ownership = OwnershipKind.Owned };
        var alias = new LocalVariable("alias", account) { InfersOwnership = true };
        var mutate = new Method("Mutate", f.Void, [], default) { DeclaredThisTier = ThisTier.Borrowed };
        var read = new Method("Read", f.Void, [], default) { DeclaredThisTier = ThisTier.ReadonlyRef };
        InvocationExpression call(Method method, LocalVariable receiver)
        {
            return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(receiver), method.Name, f.Void), [], f.Void, method, []);
        }

        var body = HandBuiltModel.Block(Declare(original, Fresh(account)), Declare(alias, Ref(original)), Run(call(mutate, original)), Run(call(read, alias)));
        Assert.Equal(ThisTier.ReadonlyRef, LocalOwnership.For(body).Of(alias));
        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    // A frozen lease forbids writes to its source while it lives (ownership-v2 Requirement 7.3) and a readonly
    // view does not (7.2), so a field written through the source under a live alias leaves it only the view
    // (owned-fields Requirement 18.4): the write itself is the mutation, with no borrowing call to show it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFieldWriteThroughTheSourceLeavesALiveAliasOnlyAReadonlyView(bool compound)
    {
        var account = HandBuiltModel.OwnedClass("Account");
        var balance = new Field("Balance", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = account };
        account.FieldsList.Add(balance);
        var original = new LocalVariable("original", account) { Ownership = OwnershipKind.Owned };
        var alias = new LocalVariable("alias", account) { InfersOwnership = true };
        var read = new Method("Read", f.Void, [], default) { DeclaredThisTier = ThisTier.ReadonlyRef };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Ref(original), balance.Name, balance.Type, member: new FieldResult(balance, account, []));
        var one = HandBuiltModel.Literal(f.Int32, 1);
        Expression write = compound
            ? new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, one, f.Int32, null, IncrementForm.None)
            : new AssignmentExpression(HandBuiltModel.Node(), target, one, f.Int32);
        var reading = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(alias), read.Name, f.Void), [], f.Void, read, []);

        var body = HandBuiltModel.Block(Declare(original, Fresh(account)), Declare(alias, Ref(original)), Run(write), Run(reading));

        Assert.Equal(ThisTier.ReadonlyRef, LocalOwnership.For(body).Of(alias));
        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    private static LocalVariable Input(IMistType type, OwnershipKind ownership)
    {
        var view = ownership == OwnershipKind.Unrestricted;
        var parameter = new Parameter("input", type, new ParameterModifier(IsReadonly: view, IsRef: view, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        return new LocalVariable("input", type) { Ownership = ownership, Parameter = parameter, IsRef = view, IsReadonly = view };
    }

    private LocalVariable Inferred(string name)
    {
        return new LocalVariable(name, f.Token) { InfersOwnership = true };
    }

    private Method Lend(OwnershipKind ownership)
    {
        return new Method("Inspect", f.Void, [Owned("value", f.Token, ownership)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }
}