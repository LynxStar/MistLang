using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConsumedConversionLifetimeTests
{
    [Fact]
    public void AConversionIntoACloneNewtypeEndsItsOperandsLifetimeSoOnlyTheCopyIsReleased()
    {
        var f = new LifetimeFragments();
        var ticket = f.DisciplinedValue("class", SubstructuralDiscipline.Linear);
        var pass = f.DisciplinedValue("class", SubstructuralDiscipline.Linear);
        var copy = new CastOperator(pass, new Parameter("value", ticket), isImplicit: false, default) { DeclaringType = (ClassType)pass, CopiesClone = true };
        var t = f.Local("t", ticket);
        var p = f.Local("p", pass);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(t, Fresh(ticket)), Declare(p, Cast(copy, Ref(t), pass))));

        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(t));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(p));
    }

    private static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    private static CastExpression Cast(CastOperator conversion, Expression operand, IMistType target)
    {
        return new CastExpression(HandBuiltModel.Node(), operand, target, [new ConversionFunction(conversion, conversion.SourceParameter.Type, target)], target);
    }
}