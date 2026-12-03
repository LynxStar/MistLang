using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class SelectedPlaceTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly Field motor;
    private readonly Field mileage;

    public SelectedPlaceTests()
    {
        var car = Class("Car", new MemberModifiers { IsOwned = true });
        motor = Hold(car, "Motor", f.Engine);
        mileage = Hold(car, "Mileage", f.Int32);
    }

    [Fact]
    public void AValueThatSelectsNothingIsReadThroughItsTransparentConversion()
    {
        var read = Ref(Local("a", f.Engine, OwnershipKind.Owned));
        var converted = new ImplicitConversionExpression(HandBuiltModel.Node(), read, f.Engine, []);

        Assert.Same(read, SelectedPlaces.Resolved(converted));
    }

    [Fact]
    public void ASelectionWithNoArmHasNoPlace()
    {
        var empty = new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32), [], f.Engine);

        Assert.Same(empty, SelectedPlaces.Resolved(empty));
    }

    [Theory]
    [InlineData("one local", true)]
    [InlineData("two locals", false)]
    [InlineData("one owned field of an owned local", true)]
    [InlineData("one plain field of an owned local", false)]
    [InlineData("one owned field of a shared local", false)]
    [InlineData("one owned field of an inferred local", true)]
    public void ASelectionWhoseArmsAllNameOnePlaceIsThatPlace(string arms, bool resolved)
    {
        var car = motor.DeclaringType!;
        var owned = Local("c", car, OwnershipKind.Owned);
        var (left, right) = arms switch
        {
            "one local" => (Ref(owned), Ref(owned)),
            "two locals" => (Ref(owned), Ref(Local("d", car, OwnershipKind.Owned))),
            "one owned field of an owned local" => (Access(Ref(owned), motor), Access(Ref(owned), motor)),
            "one plain field of an owned local" => (Access(Ref(owned), mileage), Access(Ref(owned), mileage)),
            "one owned field of a shared local" => Both(Local("s", car), motor),
            _ => Both(Local("i", car, infers: true), motor),
        };
        var selection = new CoalesceExpression(HandBuiltModel.Node(), left, right, left.Type);

        Assert.Same(resolved ? left : selection, SelectedPlaces.Resolved(selection));
    }

    private static (Expression Left, Expression Right) Both(LocalVariable holder, Field field)
    {
        return (Access(Ref(holder), field), Access(Ref(holder), field));
    }
}