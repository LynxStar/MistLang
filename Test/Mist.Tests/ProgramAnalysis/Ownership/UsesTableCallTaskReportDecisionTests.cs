using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableCallTaskReportDecisionTests
{
    private static readonly MemberModifiers Static = new() { IsStatic = true };

    private readonly UsesFragments u = new();

    // ownership-v3 Requirement 9.4: `x == void` is a Read, but an operator a program declares is a
    // call, judged by the Tier each of its parameters writes. A declared `==` or `!=` is that call,
    // never the built-in comparison's Read.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeclaredEqualityOperatorIsACallOfItsOperandsAndNotABuiltInRead(bool differs)
    {
        var (written, declared) = differs ? (BinaryOperatorKind.NotEqual, OperatorKind.NotEqual) : (BinaryOperatorKind.Equal, OperatorKind.EqualEqual);
        var a = u.Local("a", u.F.Engine);
        var b = u.Local("b", u.F.Engine);
        var compare = new Operator(declared, u.F.Int32, [UsesFragments.Taking("borrowed", u.F.Engine), UsesFragments.Taking("frozen", u.F.Engine)], Static)
        {
            DeclaringType = u.F.Engine,
        };
        var compared = new BinaryExpression(HandBuiltModel.Node(), UsesFragments.Ref(a), written, UsesFragments.Ref(b), u.F.Int32) { Operator = compare };

        var made = Assert.Single(u.At(compared));

        Assert.Equal(["a:Borrow", "b:Freeze"], UsesFragments.Uses(made));
        Assert.Equal([compare.ParametersList[0], compare.ParametersList[1]], made.Uses.Select(use => use.For));
    }

    // A conversion whose target type failed to resolve has already been reported where it failed, so the
    // ownership check holds its indeterminate-type guard and does not add a second complaint that an
    // owned value was handed to an ordinary type. The same conversion into an ordinary type is refused.
    [Fact]
    public void AnOwnedValueConvertedIntoATypeThatFailedToResolveIsNotRefusedAsShared()
    {
        Expression engine(string name)
        {
            return UsesFragments.Ref(u.Local(name, u.F.Engine));
        }

        var widened = new ImplicitConversionExpression(HandBuiltModel.Node(), engine("e"), ErrorType.Instance, []);
        var cast = new CastExpression(HandBuiltModel.Node(), engine("c"), ErrorType.Instance, [], ErrorType.Instance);
        var tested = new CastExpression(HandBuiltModel.Node(), engine("t"), ErrorType.Instance, [], ErrorType.Instance) { IsConditional = true };
        var ordinary = new ImplicitConversionExpression(HandBuiltModel.Node(), engine("o"), u.Top, []);

        Assert.Empty(UsesFragments.Refused(u.At(widened)));
        Assert.Empty(UsesFragments.Refused(u.At(cast)));
        Assert.Empty(UsesFragments.Refused(u.At(tested)));
        Assert.Equal([RowReason.Shared], UsesFragments.Refused(u.At(ordinary)));
    }

    // A clone is a call of the Clone() the source's type runs, and a class that declares none runs the one
    // it inherits, so the clone uses its source at the level that inherited Clone() states.
    [Fact]
    public void ACloneOfATypeThatInheritsItsCloneUsesTheSourceAtTheInheritedClonesLevel()
    {
        u.Signs(CloneFragments.Clone(u.F.Animal), ThisTier.Frozen);
        var clone = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("b", u.F.Dog, Holder.Borrowed)));

        Assert.True(UsesTable.IsCloneCall(clone, u.View(clone)));
        Assert.Equal(["b:Freeze"], UsesFragments.Uses(Assert.Single(u.Operand(clone).First)));
    }
}