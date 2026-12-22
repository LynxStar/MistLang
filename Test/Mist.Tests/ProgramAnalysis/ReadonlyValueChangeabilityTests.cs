using Mist.Generated;
using Mist.ProgramAnalysis.Handling;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReadonlyValueChangeabilityTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly Changeability changeability;

    public ReadonlyValueChangeabilityTests()
    {
        changeability = new Changeability(f.Clones());
    }

    [Theory]
    [InlineData("number", false)]
    [InlineData("class", true)]
    [InlineData("struct of numbers", false)]
    [InlineData("struct holding a class", true)]
    [InlineData("readonly class of numbers", false)]
    [InlineData("readonly class holding a class", true)]
    [InlineData("tuple of numbers", false)]
    [InlineData("tuple holding a class", true)]
    [InlineData("function returning a number", false)]
    [InlineData("function returning a class", true)]
    [InlineData("failed type", false)]
    public void TypeCountsWhereSomethingCouldChangeItsValue(string shape, bool changes)
    {
        var deciding = changeability.Of(Shape(shape));

        Assert.Equal(changes, deciding is null);
        Assert.Empty(deciding ?? []);
    }

    [Fact]
    public void TypeParameterDecidesForItself()
    {
        var parameter = DeclarationFragments.Parameter(f.Shelf, f.Shelf.Scope, "U");

        Assert.Same(parameter, Assert.Single(changeability.Of(parameter)!));
        Assert.Same(parameter, Assert.Single(changeability.Of(Tuple(f.Int32, parameter))!));
        Assert.Null(changeability.Of(Tuple(f.Counter, parameter)));
    }

    [Fact]
    public void OpenValueIsJudgedAtTheTypeItIsClosedWith()
    {
        var parameter = DeclarationFragments.Parameter(f.Shelf, f.Shelf.Scope, "U");

        Assert.Empty(changeability.Closed(parameter, TypeSubstitution.ForParameters([parameter], [f.Int32])));
        Assert.Null(Assert.Single(changeability.Closed(parameter, TypeSubstitution.ForParameters([parameter], [f.Counter]))));
        Assert.Empty(changeability.Closed(parameter, TypeSubstitution.ForParameters([parameter], [f.Engine])));
        Assert.Null(Assert.Single(changeability.Closed(null, TypeSubstitution.Empty)));
    }

    private IMistType Shape(string shape)
    {
        return shape switch
        {
            "number" => f.Int32,
            "class" => f.Counter,
            "struct of numbers" => Holding(new StructType("Pair", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()), f.Int32),
            "struct holding a class" => Holding(new StructType("Pair", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()), f.Counter),
            "readonly class of numbers" => Holding(Class("Reading", new MemberModifiers { IsReadonly = true }), f.Int32),
            "readonly class holding a class" => Holding(Class("Reading", new MemberModifiers { IsReadonly = true }), f.Counter),
            "tuple of numbers" => Tuple(f.Int32, f.Int32),
            "tuple holding a class" => Tuple(f.Int32, f.Counter),
            "function returning a number" => new FunctionType([f.Counter], f.Int32),
            "function returning a class" => new FunctionType([], f.Counter),
            _ => ErrorType.Instance,
        };
    }

    private static ConcreteType Holding(ConcreteType holder, IMistType type)
    {
        var isReadonly = holder.Modifiers.IsReadonly;
        holder.FieldsList.Add(new Field("Value", type, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = isReadonly }) { DeclaringType = holder });
        return holder;
    }
}