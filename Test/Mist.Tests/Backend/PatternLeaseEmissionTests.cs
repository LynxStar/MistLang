using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PatternLeaseEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear, "ref Gauge e = ref m;")]
    [InlineData(SubstructuralDiscipline.Affine, "ref Gauge e = ref m;")]
    [InlineData(SubstructuralDiscipline.None, "m is Gauge e")]
    public void ABranchBorrowsOnlyLocatedStructs(SubstructuralDiscipline discipline, string expected)
    {
        var gauge = HandBuiltModel.Struct("Gauge");
        gauge.Modifiers = new MemberModifiers { Discipline = discipline, IsOwned = true };
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), gauge, binding);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(f.Local("m", gauge)), pattern, f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(Return(Ref(binding))), null);

        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));
        var emitted = Emitted(HandBuiltModel.Block(branch));

        Assert.Contains(expected, emitted);
        Assert.Contains("return e;", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GuardAndResultUseTheSameFieldOrHeldTemporary(bool held)
    {
        var gauge = HandBuiltModel.Struct("Gauge");
        gauge.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var binding = f.Local("e", gauge, held ? OwnershipKind.Owned : OwnershipKind.Borrowed);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), gauge, binding);
        var field = new Field("G", gauge, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        Expression source = held
            ? f.Call(new Method("Make", gauge, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink })
            : Ref(field);
        var guard = new MemberAccessExpression(HandBuiltModel.Node(), Ref(binding), "Ready", f.Boolean);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Ref(binding), "Rpm", f.Int32);
        var choice = new SwitchExpression(HandBuiltModel.Node(), source,
            [new SwitchArm(HandBuiltModel.Node(), pattern, guard, read)], f.Int32);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        if(held)
        {
            plan.HoldSwitch(choice);
        }

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));
        var location = held ? Regex.Match(emitted, @"Gauge (?<slot>__e\d+) = default!;").Groups["slot"].Value : "this.G";

        Assert.NotEmpty(location);
        Assert.Contains("Gauge _", emitted);
        Assert.Contains(location + ".Ready", emitted);
        Assert.Contains(location + ".Rpm", emitted);
        if(held)
        {
            Assert.Contains("switch (" + location + ")", emitted);
        }
    }
}