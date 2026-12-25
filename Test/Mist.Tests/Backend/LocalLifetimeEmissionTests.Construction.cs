using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

public sealed partial class LocalLifetimeEmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AScopedInitializerKeepsTheSelectedStateWithoutReevaluatingTheOtherBranch(bool coalesce)
    {
        var node = HandBuiltModel.Node();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Relevant);
        var make = new Method("Wrap", type, [new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true });
        var pending = Drop(f.Local("pending", f.Task));
        var scoped = f.Call(make, BumpTemporary());
        Expression choice = coalesce
            ? new CoalesceExpression(node, f.Call(new Method("Optional", f.Optional(type), [new Parameter("n", f.Int32)],
                new MemberModifiers { IsStatic = true }), pending), scoped, type)
            : new SwitchExpression(node, f.Condition(),
            [
                new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, scoped),
                new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, f.Call(make, pending)),
            ], type);
        using var construction = ConstructionLowering.Enter();
        using var plan = LifetimeLowering.Enter(LifetimePlan.Empty);

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("picked", type), choice)));

        Assert.Equal(1, emitted.Split("await pending", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, emitted.Split(".Bump()", StringSplitOptions.None).Length - 1);
        Assert.Equal(2, emitted.Split("MistConstruction.Store(", StringSplitOptions.None).Length - 1);
        Assert.Contains(".Drop();", emitted, StringComparison.Ordinal);
    }
}