using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A conversion into a clone newtype that copies an owned value field by field moves its operand, so the operand is
/// not used again and a lease of it is no source for the copy.
/// </summary>
[Trait("Tier", "2")]
public sealed class ConsumedConversionFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType pass = Class("Stub", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });

    [Fact]
    public void TheOperandIsMovedSoALaterUseIsRefused()
    {
        var t = Local("t", f.Ticket, OwnershipKind.Owned);
        var p = Local("p", pass, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(t, New(f.Ticket)), Declare(p, Converted(Ref(t))), Declare(Local("id", f.Int32), Access(Ref(t, 37), f.Id)));

        var refused = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), body));

        Assert.Equal("MIST0227", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void TheCopyOfAnOwnedOperandIsOwned()
    {
        var t = Local("t", f.Ticket, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(t, New(f.Ticket)), Declare(Local("p", pass, OwnershipKind.Owned), Converted(Ref(t))));

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Fact]
    public void ALeaseIsNoOperandToCopy()
    {
        var lent = Bound(Parameter("lent", f.Ticket, OwnershipKind.Borrowed));
        var body = HandBuiltModel.Block(Declare(Local("p", pass, OwnershipKind.Owned), Converted(Ref(lent, 37))));

        Assert.Contains(f.Model.Analyze(new OwnershipAnalyzer(), body), found => found.Number.Value == "MIST0264" && Assert.IsType<SourceRange>(found.Location).Offset == 37);
    }

    private CastExpression Converted(Expression operand)
    {
        var copy = new CastOperator(pass, new Parameter("value", f.Ticket), isImplicit: false, default) { DeclaringType = pass, CopiesClone = true };
        return new CastExpression(HandBuiltModel.Node(), operand, pass, [new ConversionFunction(copy, f.Ticket, pass)], pass);
    }
}