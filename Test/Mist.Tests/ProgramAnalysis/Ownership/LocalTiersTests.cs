using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class LocalTiersTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void ADisplacedArrayLoanHasNoOwningTemporaryToEnd()
    {
        var element = QualifiedType.Create(f.Token, OwnershipKind.Borrowed);
        var type = new ConstructedType(f.Model.Type("Array<,>"), [element, new LiftedType(f.Int32, 1)]);
        var slot = new IndexExpression(HandBuiltModel.Node(), Ref(f.Local("array", type)), HandBuiltModel.Literal(f.Int32, 0), element);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), slot, Ref(f.Local("next")), f.Token);
        var declaration = Declare(f.Local("old", f.Token, OwnershipKind.Borrowed), replace);

        Assert.False(EndedValues.IsTemporary(replace));
        Assert.Empty(LentValues.LoanedBy(new FlowGraphs(), declaration, LocalTiers.Declared));
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, false, false, "Owner", false)]
    [InlineData(OwnershipKind.Borrowed, true, false, "BorrowedRef", true)]
    [InlineData(OwnershipKind.Unrestricted, true, true, "ReadonlyRef", true)]
    public void AWrittenTierIsTheAnswerWhateverTheCheckHolds(OwnershipKind written, bool isRef, bool isReadonly, string tier, bool loan)
    {
        var local = new LocalVariable("held", f.Token) { Ownership = written, IsRef = isRef, IsReadonly = isReadonly };
        var contrary = loan ? Holder.Owner : Holder.Frozen;
        var tiers = new LocalTiers(_ => contrary, _ => null);

        Assert.Equal(Enum.Parse<Holder>(tier), tiers.Of(local));
        Assert.Equal(loan, tiers.IsLoan(local));
        Assert.Equal(loan, LocalTiers.Declared.IsView(new FlowGraphs(), With(Ref(local), HandBuiltModel.Block())));
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, true, true)]
    [InlineData(OwnershipKind.Frozen, false, false)]
    public void ATierWrittenOrInferredForANameOfAnOrdinaryTypeIsNoTier(OwnershipKind written, bool isRef, bool isReadonly)
    {
        var local = new LocalVariable("shared", f.Shared) { Ownership = written, IsRef = isRef, IsReadonly = isReadonly };
        var tiers = new LocalTiers(_ => Holder.Frozen, _ => null);

        Assert.Null(tiers.Of(local));
        Assert.False(tiers.IsLoan(local));
        Assert.False(tiers.IsView(new FlowGraphs(), With(Ref(local), HandBuiltModel.Block())));
    }

    [Fact]
    public void AWrittenLeaseOfAnOrdinaryTypeHasNoTierAndStillLendsWhatItsDeclarationHolds()
    {
        var shapes = new ResultModel();
        var carrying = shapes.Result(f.Token, shapes.Text);
        var made = f.Call(new Method("Made", carrying, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink });
        var declaration = Declare(f.Local("held", carrying, OwnershipKind.Frozen), made);

        Assert.False(LocalTiers.Declared.IsLoan(declaration.Local));
        Assert.Same(made, Assert.Single(LentValues.LoanedBy(new FlowGraphs(), declaration, LocalTiers.Declared)));
    }

    [Theory]
    [InlineData("Owner", false)]
    [InlineData("Frozen", true)]
    public void ANameThatWritesNoTierHasTheOneTheCheckInferred(string inferred, bool loan)
    {
        var local = f.Local("held");
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, local) ? Enum.Parse<Holder>(inferred) : null, _ => null);

        Assert.Equal(Enum.Parse<Holder>(inferred), tiers.Of(local));
        Assert.Equal(loan, tiers.IsLoan(local));
        Assert.Equal(loan, tiers.IsView(new FlowGraphs(), With(Ref(local), HandBuiltModel.Block())));
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, false, false, null)]
    [InlineData(OwnershipKind.Unrestricted, false, true, "Borrowed")]
    [InlineData(OwnershipKind.Borrowed, false, false, "Borrowed")]
    [InlineData(OwnershipKind.Frozen, false, false, "Frozen")]
    [InlineData(OwnershipKind.Borrowed, true, false, "BorrowedRef")]
    [InlineData(OwnershipKind.Unrestricted, true, false, null)]
    public void ATupleNameIsALeaseOnlyWhereItWritesALeaseTierOrIsBoundFromOne(OwnershipKind written, bool isRef, bool bound, string? tier)
    {
        var pair = new TupleType([HandBuiltModel.OwnedStruct("Gauge"), HandBuiltModel.Class("Box")]);
        var local = new LocalVariable("held", pair) { Ownership = written, IsRef = isRef, IsReadonly = isRef && written == OwnershipKind.Unrestricted };
        var tiers = new LocalTiers(_ => Holder.Borrowed, _ => null, bound: bound ? _ => true : null);

        Assert.Equal(tier is null ? null : Enum.Parse<Holder>(tier), tiers.Of(local));
        Assert.Equal(tier is not null, tiers.Located(local));
        Assert.Equal(tier is not null, tiers.IsLoan(local));
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, true, true, "ReadonlyRef")]
    [InlineData(OwnershipKind.Unrestricted, false, false, "Borrowed")]
    public void AStructNameIsALeaseWhateverItWrites(OwnershipKind written, bool isRef, bool isReadonly, string tier)
    {
        var local = new LocalVariable("held", HandBuiltModel.OwnedStruct("Gauge")) { Ownership = written, IsRef = isRef, IsReadonly = isReadonly };
        var tiers = new LocalTiers(_ => Holder.Borrowed, _ => null);

        Assert.Equal(Enum.Parse<Holder>(tier), tiers.Of(local));
        Assert.True(tiers.Located(local));
    }

    [Fact]
    public void ANameWithNoTierWrittenOrInferredIsNoLoan()
    {
        var local = f.Local("shared", f.Plain);

        Assert.Null(LocalTiers.Declared.Of(local));
        Assert.False(LocalTiers.Declared.IsLoan(local));
        Assert.False(LocalTiers.Declared.IsView(new FlowGraphs(), With(Ref(f.Local("held")), HandBuiltModel.Block())));
        Assert.False(LocalTiers.Declared.IsView(new FlowGraphs(), With(f.New(1), HandBuiltModel.Block())));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWithBindingIsALoanOnlyWhereItsScopeHoldsALease(bool takes)
    {
        var binding = f.Local("installed");
        var scope = With(f.New(1), HandBuiltModel.Block(), binding);
        var tiers = new LocalTiers(_ => Holder.Borrowed, asked => ReferenceEquals(asked, scope) || ReferenceEquals(asked, binding) ? takes : null);

        Assert.Equal(Holder.Borrowed, tiers.Of(binding));
        Assert.Equal(!takes, tiers.IsLoan(binding));
        Assert.Equal(!takes, tiers.IsView(new FlowGraphs(), scope));
    }
}