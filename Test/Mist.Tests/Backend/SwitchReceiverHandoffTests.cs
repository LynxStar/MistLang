using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SwitchReceiverHandoffTests
{
    [Fact]
    public void AStructArmDroppedAsAReceiverHandsOnItsLocation()
    {
        var f = new LifetimeFragments();
        var type = HandBuiltModel.Struct("Eat");
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });
        type.ConstructorsList.Add(new Constructor("Eat", type, [], default) { DeclaringType = type });
        var first = f.Local("first", type);
        var second = f.Local("second", type);
        var node = HandBuiltModel.Node();
        var chosen = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, Ref(first)),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, Ref(second)),
        ], type);

        var emitted = Emitted(HandBuiltModel.Block(Declare(first, Made(type)), Declare(second, Made(type)), Run(DropOf(chosen))));

        Assert.Matches(@"ref MistOwnership\.HandedRef\(ref first, ref __e\d+\)", emitted);
        Assert.Matches(@"ref MistOwnership\.HandedRef\(ref second, ref __e\d+\)", emitted);
        Assert.DoesNotContain("ref MistOwnership.Handed(", emitted, StringComparison.Ordinal);
    }
}