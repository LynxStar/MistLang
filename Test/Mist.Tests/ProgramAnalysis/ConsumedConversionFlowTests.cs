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

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body);
        Assert.Equal(["MIST0229", "MIST0264"], found.Select(diagnostic => diagnostic.Number.Value));
        var refused = found[1];

        Assert.Equal("MIST0264", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.Contains("the copy its conversion makes", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALeaseMovedIntoAnOwnedParameterIsRefusedAsAnUnownedValue()
    {
        var lent = Bound(Parameter("lent", f.Ticket, OwnershipKind.Borrowed));
        var burn = Static("Burn", f.Void, Parameter("t", f.Ticket, OwnershipKind.Owned));
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), burn), [Ref(lent, 37)], f.Void, burn, [f.Ticket]);

        var found = f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(Run(call)));
        Assert.Equal(["MIST0229", "MIST0264"], found.Select(diagnostic => diagnostic.Number.Value));
        var refused = found[1];

        Assert.Equal("MIST0264", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void AnOwnedBindingFilledFromALeaseIsRefusedAsAnUnownedValue()
    {
        var lent = Bound(Parameter("lent", f.Ticket, OwnershipKind.Borrowed));
        var x = Local("x", f.Ticket, OwnershipKind.Owned);
        var burn = Static("Burn", f.Void, Parameter("t", f.Ticket, OwnershipKind.Owned));
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), burn), [Ref(x)], f.Void, burn, [f.Ticket]);

        var found = f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(Declare(x, Ref(lent, 37)), Run(call)));

        Assert.Equal(["MIST0229", "MIST0229", "MIST0264"], found.Select(diagnostic => diagnostic.Number.Value));
        var refused = found.Single(diagnostic => diagnostic.Number.Value == "MIST0264");

        Assert.Equal("MIST0264", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void ALeasePassedTwiceToAnOwnedParameterIsRefusedAtEachPass()
    {
        var lent = Bound(Parameter("lent", f.Ticket, OwnershipKind.Borrowed));
        var burn = Static("Burn", f.Void, Parameter("t", f.Ticket, OwnershipKind.Owned));
        InvocationExpression burnLent(int offset)
        {
            return new(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), burn), [Ref(lent, offset)], f.Void, burn, [f.Ticket]);
        }


        var refused = f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(Run(burnLent(37)), Run(burnLent(38))));

        Assert.Equal([("MIST0227", 38), ("MIST0229", 37), ("MIST0229", 38), ("MIST0264", 37), ("MIST0264", 38)],
            refused.Select(found => (found.Number.Value, Assert.IsType<SourceRange>(found.Location).Offset)).Order());
    }

    [Fact]
    public void ALeaseTheBinderClonesIsAnOperandToCopy()
    {
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
        var lent = Bound(Parameter("lent", f.Engine, OwnershipKind.Borrowed));
        var copy = new CastOperator(pass, new Parameter("value", f.Engine), isImplicit: false, default) { DeclaringType = pass, CopiesClone = true };
        var cloned = new CloneExpression(HandBuiltModel.Node(), Ref(lent));
        var converted = new CastExpression(HandBuiltModel.Node(), cloned, pass, [new ConversionFunction(copy, f.Engine, pass)], pass);
        var body = HandBuiltModel.Block(Declare(Local("p", pass, OwnershipKind.Owned), converted));

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    private CastExpression Converted(Expression operand)
    {
        var copy = new CastOperator(pass, new Parameter("value", f.Ticket), isImplicit: false, default) { DeclaringType = pass, CopiesClone = true };
        return new CastExpression(HandBuiltModel.Node(), operand, pass, [new ConversionFunction(copy, f.Ticket, pass)], pass);
    }
}