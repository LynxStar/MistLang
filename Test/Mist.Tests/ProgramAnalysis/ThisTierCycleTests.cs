using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Over hand-built bodies: members that call each other get the tier the cycle needs as a whole, whichever is asked first,
/// so one that moves an unclonable <c>this</c> makes every member that reaches it take <c>this</c> owned; and a call of an
/// abstract type's member needs the most <c>this</c> access any owned type's filler of it needs, while an ordinary type's
/// filler adds nothing.
/// </summary>
[Trait("Tier", "2")]
public sealed class ThisTierCycleTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(true, true, ThisTier.Owned)]
    [InlineData(true, false, ThisTier.Owned)]
    [InlineData(false, true, ThisTier.None)]
    [InlineData(false, false, ThisTier.None)]
    public void MembersThatCallEachOtherTakeTheTierTheCycleNeeds(bool handsOff, bool askingTheMover, ThisTier needed)
    {
        var burn = Static("Burn", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var mover = f.Body(f.Engine, "A", null);
        var caller = f.Body(f.Engine, "B", null, Run(CallOn(This(f.Engine), mover)));
        mover.Body!.Statements = handsOff ? [Run(CallOn(This(f.Engine), caller)), Run(Pass(burn, This(f.Engine)))] : [Run(CallOn(This(f.Engine), caller))];
        var tiers = new ThisTiers();

        var (first, second) = askingTheMover ? (mover, caller) : (caller, mover);

        Assert.Equal(needed, tiers.Inferred(first));
        Assert.Equal(needed, tiers.Inferred(second));
    }

    [Theory]
    [InlineData("an owned filler that hands this on", ThisTier.Owned)]
    [InlineData("an owned filler that only reads", ThisTier.None)]
    [InlineData("an ordinary filler that takes this owned", ThisTier.None)]
    public void ACallOfAnAbstractMemberNeedsWhatItsOwnedFillersNeed(string filler, ThisTier needed)
    {
        var giving = new AbstractType("IGive", "Probe", new Scope(null), null, null);
        var slot = new Method("Give", f.Void, [], DeclarationFragments.Public) { DeclaringType = giving };
        giving.MethodsList.Add(slot);
        var burn = Static("Burn", f.Void, Parameter("t", f.Ticket, OwnershipKind.Owned));
        if(filler.StartsWith("an ordinary", StringComparison.Ordinal))
        {
            f.Counter.BaseAbstractTypes.Add(giving);
            _ = f.Body(f.Counter, "Give", ThisTier.Owned);
        }
        else
        {
            f.Ticket.BaseAbstractTypes.Add(giving);
            _ = f.Body(f.Ticket, "Give", null, filler.EndsWith("hands this on", StringComparison.Ordinal) ? [Run(Pass(burn, This(f.Ticket)))] : []);
        }

        f.Model.Model.Clones = new CloneDerivation([.. f.Types, giving]);
        using var entered = Enter(giving, f.Counter, f.Ticket);

        Assert.Equal(needed, new ThisTiers().Required(slot));
    }

    [Fact]
    public void AFillerStillBeingInferredCountsAtItsRunningTierForTheMembersItReaches()
    {
        var giving = new AbstractType("IGive", "Probe", new Scope(null), null, null);
        var slot = new Method("Give", f.Void, [], DeclarationFragments.Public) { DeclaringType = giving };
        giving.MethodsList.Add(slot);
        f.Ticket.BaseAbstractTypes.Add(giving);
        var set = f.Body(f.Ticket, "Set", ThisTier.Borrowed);
        var through = f.Body(f.Ticket, "Through", null, Run(CallOn(This(f.Ticket), slot)));
        var give = f.Body(f.Ticket, "Give", null, Run(CallOn(This(f.Ticket), through)), Run(CallOn(This(f.Ticket), set)));
        f.Model.Model.Clones = new CloneDerivation([.. f.Types, giving]);
        using var entered = Enter(giving, f.Counter, f.Ticket);
        var tiers = new ThisTiers();

        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(give));
        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(through));
    }

    private IDisposable Enter(params DeclaredType[] more)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(f.Engine);
        unit.Types.AddRange(more);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}