using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class InferredLoanTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AScopedInferredBorrowPreservesTheSource()
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = Inferred("alias");
        var body = HandBuiltModel.Block(Declare(original, f.New(1)),
            HandBuiltModel.Block(Declare(alias, Ref(original)), Run(f.Call(Lend(OwnershipKind.Borrowed), Ref(alias)))), Run(f.Call(f.Peek, Ref(original))));

        Assert.Equal(Holder.Borrowed, Results(body).TierOf(alias));
        Assert.Empty(Analyze(body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TransitiveAndSelectedAliasesCannotEscalateSourceRights(bool readonlyRef)
    {
        var input = CheckFragments.Lent("input", readonlyRef ? "readonly ref" : "frozen", f.Token);
        var first = Inferred("first");
        var second = Inferred("second");
        var mutate = new Method("Mutate", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Borrowed };
        f.Token.MethodsList.Add(mutate);
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), Ref(second), mutate.Name, f.Void);
        var call = new InvocationExpression(HandBuiltModel.Node(), receiver, [], f.Void, mutate, []);
        var body = HandBuiltModel.Block(Declare(first, Ref(input)), Declare(second, f.Selected("switch", Ref(first), Ref(input))), Run(call));

        Assert.Contains(Analyze(body), diagnostic => diagnostic.Descriptor == ProgramAnalysisDiagnostics.NoTierFits);
    }

    [Fact]
    public void AnAliasWithIncompatibleOwnerAndSourceUsesHasNoTier()
    {
        var take = new Method("Take", f.Void, [Owned("value", f.Token)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = Inferred("alias");
        var body = HandBuiltModel.Block(Declare(original, f.New(1)),
            HandBuiltModel.Block(Declare(alias, Ref(original)), Run(f.Call(take, Ref(alias)))), Run(f.Call(f.Peek, Ref(original))));

        Assert.Contains(Analyze(body), diagnostic => diagnostic.Descriptor == ProgramAnalysisDiagnostics.NoTierFits);
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    public void FreshInferredOwnersCanLend(OwnershipKind ownership)
    {
        var local = Inferred("local");
        var body = HandBuiltModel.Block(Declare(local, f.New(1)), Run(f.Call(Lend(ownership), Ref(local))));
        Assert.Equal(Holder.Owner, Results(body).TierOf(local));
        Assert.Empty(Analyze(body));
    }

    [Fact]
    public void ExplicitOwnedAnnotationKeepsItsMove()
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = f.Local("alias", ownership: OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(original, f.New(1)), HandBuiltModel.Block(Declare(alias, Ref(original))), Run(f.Call(f.Peek, Ref(original))));
        Assert.Contains(Analyze(body), diagnostic => diagnostic.Number.Value == "MIST0227");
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
        var body = HandBuiltModel.Block(Declare(original, f.New(1)), loop ? f.While(lease) : lease, Run(f.Call(f.Peek, Ref(original))));
        Assert.Equal(Holder.Borrowed, Results(body).TierOf(first));
        Assert.Equal(Holder.Borrowed, Results(body).TierOf(second));
        Assert.Empty(Analyze(body));
    }

    [Fact]
    public void OverlappingMutableDemandsHaveNoValidLoanAssignment()
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = Inferred("alias");
        var body = HandBuiltModel.Block(Declare(original, f.New(1)), Declare(alias, Ref(original)),
            Run(f.Call(Lend(OwnershipKind.Borrowed), Ref(alias))), Run(f.Call(Lend(OwnershipKind.Borrowed), Ref(original))));
        Assert.Contains(Analyze(body), diagnostic => diagnostic.Descriptor == ProgramAnalysisDiagnostics.NoTierFits);
    }

    [Fact]
    public void LendingThroughAnAliasPreservesTheOwnerOfAFreshValue()
    {
        var account = HandBuiltModel.OwnedClass("Account");
        var original = new LocalVariable("original", account) { InfersOwnership = true };
        var alias = new LocalVariable("alias", account) { InfersOwnership = true };
        var inspect = new Method("Inspect", f.Void, [Owned("value", account, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block(Declare(original, Fresh(account)),
            HandBuiltModel.Block(Declare(alias, Ref(original)), Run(f.Call(inspect, Ref(alias)))), Run(f.Call(inspect, Ref(original))));
        Assert.Equal(Holder.Owner, Results(body, account).TierOf(original));
        Assert.Equal(Holder.Borrowed, Results(body, account).TierOf(alias));
        Assert.Empty(Analyze(body, account));
    }

    [Fact]
    public void AMutatingCallOnTheWholeSourceConflictsEvenWithAReadonlyView()
    {
        var account = HandBuiltModel.OwnedClass("Account");
        var original = new LocalVariable("original", account) { Ownership = OwnershipKind.Owned };
        var alias = new LocalVariable("alias", account) { InfersOwnership = true };
        var mutate = new Method("Mutate", f.Void, [], default) { DeclaringType = account, DeclaredThisTier = ThisTier.Borrowed };
        account.MethodsList.Add(mutate);
        var read = new Method("Read", f.Void, [], default) { DeclaringType = account, DeclaredThisTier = ThisTier.ReadonlyRef };
        account.MethodsList.Add(read);
        InvocationExpression call(Method method, LocalVariable receiver)
        {
            return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(receiver), method.Name, f.Void), [], f.Void, method, []);
        }

        var body = HandBuiltModel.Block(Declare(original, Fresh(account)), Declare(alias, Ref(original)), Run(call(mutate, original)), Run(call(read, alias)));
        var diagnostics = Analyze(body, account);

        Assert.Same(ProgramAnalysisDiagnostics.NoTierFits, Assert.Single(diagnostics).Descriptor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneUntieredOperandKeepsTheIndependentRefusalOnTheSameCall(bool retry)
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = Inferred("alias");
        var other = CheckFragments.Lent("other", "frozen", f.Token);
        var spare = f.Local("spare", ownership: OwnershipKind.Owned);
        var extra = Inferred("extra");
        var changeBoth = new Method("ChangeBoth", f.Void,
            [Owned("first", f.Token, OwnershipKind.Borrowed), Owned("second", f.Token, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true });
        var loan = new LocalReferenceExpression(HandBuiltModel.Node(39), original);
        var unavailable = new LocalReferenceExpression(HandBuiltModel.Node(40), other);
        Statement[] later = retry
            ? [Declare(spare, f.New(1)), Declare(extra, Ref(spare)), Run(f.Call(f.Lend, Ref(spare))), Run(f.Call(f.Lend, Ref(extra)))]
            : [];
        var body = HandBuiltModel.Block(
        [
            Declare(original, f.New(1)),
            Declare(alias, Ref(original)),
            Run(f.Call(changeBoth, loan, unavailable)),
            Run(f.Call(f.Lend, Ref(alias))),
            .. later,
        ]);
        var member = new Method("Run", f.Void, [other.Parameter!], new MemberModifiers { IsStatic = true }) { Body = body };

        var diagnostics = f.Model.Analyze(new OwnershipCheckAnalyzer(), body, [f.Token, f.Sink], member: member);

        Assert.Equal(
            [(39, "MIST0569"), (40, "MIST0230")],
            diagnostics.Select(d => (Assert.IsType<SourceRange>(d.Location).Offset, d.Number.Value)).OrderBy(d => d.Offset));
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
        var read = new Method("Read", f.Void, [], default) { DeclaringType = account, DeclaredThisTier = ThisTier.ReadonlyRef };
        account.MethodsList.Add(read);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Ref(original), balance.Name, balance.Type, member: new FieldResult(balance, account, []));
        var one = HandBuiltModel.Literal(f.Int32, 1);
        Expression write = compound
            ? new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, one, f.Int32, null, IncrementForm.None)
            : new AssignmentExpression(HandBuiltModel.Node(), target, one, f.Int32);
        var reading = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(alias), read.Name, f.Void), [], f.Void, read, []);

        var body = HandBuiltModel.Block(Declare(original, Fresh(account)), Declare(alias, Ref(original)), Run(write), Run(reading));

        Assert.Equal(Holder.ReadonlyRef, Results(body, account).TierOf(alias));
        Assert.Empty(Analyze(body, account));
    }

    private OwnershipResults Results(Block body, params MistType[] types)
    {
        return OwnershipResults.Of(f.Model.Context(new OwnershipCheckAnalyzer(), new DiagnosticBag(), body, [f.Token, f.Sink, .. types]));
    }

    private IReadOnlyList<Diagnostic> Analyze(Block body, params MistType[] types)
    {
        return f.Model.Analyze(new OwnershipCheckAnalyzer(), body, [f.Token, f.Sink, .. types]);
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