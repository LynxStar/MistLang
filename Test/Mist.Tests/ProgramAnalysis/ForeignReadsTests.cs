using System.Collections.Immutable;
using Mist.ProgramAnalysis.Handling;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ForeignReadsTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ImmutableHashSet<Held> held = [new Held(new object())];

    [Theory]
    [InlineData("listed collection of numbers", true)]
    [InlineData("listed collection of objects", false)]
    [InlineData("listed map of numbers to objects", false)]
    [InlineData("unlisted collection of numbers", false)]
    [InlineData("Mist collection of numbers", false)]
    [InlineData("array of numbers", true)]
    [InlineData("array of objects", false)]
    public void ReadingElementsIsHarmlessWhereTheEnumerationIsCertainAndNoElementCanChange(string shape, bool harmless)
    {
        Assert.Equal(harmless, Left(ArgumentReading.Elements, Collection(shape)).IsEmpty);
    }

    [Fact]
    public void OpenElementsAreJudgedWhereTheyAreClosed()
    {
        var parameter = DeclarationFragments.Parameter(f.Shelf, f.Shelf.Scope, "U");

        Assert.Same(parameter, Assert.Single(Left(ArgumentReading.Elements, Of(Declaring("GetEnumerator", isReadonly: true, isForeign: true), parameter))).OnlyIf);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void PrintingIsHarmlessWhereDotNetListsTheTypesOwnText(bool isReadonly, bool isForeign, bool harmless)
    {
        Assert.Equal(harmless, Left(ArgumentReading.Text, Declaring("ToString", isReadonly, isForeign)).IsEmpty);
    }

    [Fact]
    public void UnlistedParameterReadsNothingForCertain()
    {
        Assert.Equal(held, Left(ArgumentReading.Unknown, Collection("listed collection of numbers")));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AnIntrinsicDeclaredToOnlyReadAnUnknownPrintsIt(bool isReadonly, bool isListed, bool harmless)
    {
        var parameter = new Parameter("value", UnknownType.Instance, new ParameterModifier(isReadonly, IsRef: false, OwnershipKind.Unrestricted));
        var argument = new HandedArgument(HandlingFragments.Use(HandlingFragments.Named("text", Declaring("ToString", isListed, isForeign: true))), parameter, "value", IsByWritableReference: false);

        Assert.Equal(harmless, new ForeignReads(new Changeability(f.Clones())).Left(held, argument).IsEmpty);
    }

    private ImmutableHashSet<Held> Left(ArgumentReading reading, IMistType type)
    {
        return new ForeignReads(new Changeability(f.Clones())).Left(held, reading, type);
    }

    private IMistType Collection(string shape)
    {
        return shape switch
        {
            "listed collection of numbers" => Of(Declaring("GetEnumerator", isReadonly: true, isForeign: true), f.Int32),
            "listed collection of objects" => Of(Declaring("GetEnumerator", isReadonly: true, isForeign: true), f.Counter),
            "listed map of numbers to objects" => Of(Declaring("GetEnumerator", isReadonly: true, isForeign: true), f.Int32, f.Counter),
            "unlisted collection of numbers" => Of(Declaring("GetEnumerator", isReadonly: false, isForeign: true), f.Int32),
            "Mist collection of numbers" => Of(Declaring("GetEnumerator", isReadonly: true, isForeign: false), f.Int32),
            "array of numbers" => Of(Array(), f.Int32),
            _ => Of(Array(), f.Counter),
        };
    }

    private static ClassType Declaring(string member, bool isReadonly, bool isForeign)
    {
        var type = Class("Bag", default);
        type.MethodsList.Add(new Method(member, type, [], DeclarationFragments.Public with { IsReadonly = isReadonly, IsClrProjected = isForeign }) { DeclaringType = type });
        return type;
    }

    private static StructType Array()
    {
        return new StructType("Array<,>", "Standard", new Scope(null), null, null);
    }

    private static ConstructedType Of(ConcreteType definition, params IMistType[] arguments)
    {
        return new ConstructedType(definition, arguments);
    }
}