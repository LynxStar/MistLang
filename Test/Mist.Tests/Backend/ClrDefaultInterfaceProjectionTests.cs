using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

// What the real ambient provider reads off the compiled C# interfaces in InteropFixtures' DefaultInterfaceFixtures.cs.
[Trait("Tier", "2")]
public sealed class ClrDefaultInterfaceProjectionTests(AmbientTypeProviderV2InteropFixture fixture)
    : IClassFixture<AmbientTypeProviderV2InteropFixture>
{
    [Fact]
    public void OnlyAnInstanceMemberWithItsOwnBody_CarriesANativeBody()
    {
        var greeter = Interface("IGreeter");

        Assert.Equal(
            ["Bracket:False", "Greet:True", "Name:False"],
            greeter.MethodsList.Select(method => $"{method.Name}:{method.HasNativeBody}").Order(StringComparer.Ordinal));
        Assert.All(greeter.MethodsList, method => Assert.Null(method.Body));
    }

    [Theory]
    [InlineData("IShoutingGreeter", false)]
    [InlineData("IStrictGreeter", true)]
    public void AnInterfacesExplicitRestatement_IsRecordedAgainstTheSlotItRestates(string name, bool reabstracted)
    {
        var (slot, isAbstract) = Assert.Single(Interface(name).NativeSlotOverridesList);

        Assert.Same(Interface("IGreeter").MethodsList.Single(method => method.Name == "Greet"), slot);
        Assert.Equal(reabstracted, isAbstract);
    }

    [Fact]
    public void ASetterWithItsOwnBody_CarriesANativeBody()
    {
        Assert.Equal(
            ["Level:False", "Preset:True"],
            Interface("IDial").PropertiesList.Select(property => $"{property.Name}:{property.Setter!.HasNativeBody}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AnInterfacesExplicitProperty_IsRecordedAgainstTheSetterItRestates()
    {
        var dial = Interface("IDial");
        var restated = Interface("ITunedDial").NativeSetterOverridesList;

        Assert.All(restated, each => Assert.Same(dial, each.Closing));
        Assert.All(restated, each => Assert.Contains(each.Slot, dial.PropertiesList));
        Assert.Equal(["Level:False", "Preset:True"], restated.Select(each => $"{each.Slot.Name}:{each.IsAbstract}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AnExplicitPropertyOfOneClosing_IsRecordedForThatClosingAlone()
    {
        var (closing, slot, isAbstract) = Assert.Single(Interface("ITextCell").NativeSetterOverridesList);

        Assert.Equal("String", Assert.Single(Assert.IsType<ConstructedType>(closing).TypeArguments).Name);
        Assert.Equal("Held", slot.Name);
        Assert.False(isAbstract);
    }

    [Fact]
    public void ExplicitPropertiesOfLikeNamedInterfaces_AreEachRecordedForTheOneTheyName()
    {
        var restated = Interface("IBoard<>").NativeSetterOverridesList;

        Assert.Equal(
            ["IGauge:False", "IGauge<Array<T, unknown>>:True", "IGauge<T>:False", "Panel<Int32>.ILower:True", "Panel<Int32>.IUpper:False"],
            restated.Select(each => $"{each.Closing.Name}:{each.IsAbstract}").Order(StringComparer.Ordinal));
        Assert.All(restated, each => Assert.Equal("Mark", each.Slot.Name));
    }

    [Fact]
    public void AnInterfacesExplicitIndexer_IsRecordedAgainstTheOverloadItRestates()
    {
        var shelf = Interface("IShelf<>");
        var restated = Interface("ILabelledShelf").NativeIndexerSetterOverridesList;

        Assert.All(restated, each => Assert.Equal("Int32", Assert.Single(Assert.IsType<ConstructedType>(each.Closing).TypeArguments).Name));
        Assert.All(restated, each => Assert.Contains(each.Slot, shelf.IndexersList));
        Assert.Equal(["slot:True", "label:False"], restated.Select(each => $"{Assert.Single(each.Slot.ParametersList).Name}:{each.IsAbstract}").OrderDescending(StringComparer.Ordinal));
    }

    [Fact]
    public void AnIndexersInitAccessor_IsProjectedAsOne()
    {
        var shelf = (ClassType)fixture.Model.TypesByFQN["Mist.Tests.InteropFixtures.InitShelf"];

        Assert.Equal(
            ["label:False", "slot:True"],
            shelf.IndexersList.Select(indexer => $"{Assert.Single(indexer.ParametersList).Name}:{indexer.Setter!.IsInit}").Order(StringComparer.Ordinal));
    }

    private AbstractType Interface(string name)
    {
        return (AbstractType)fixture.Model.TypesByFQN[$"Mist.Tests.InteropFixtures.{name}"];
    }
}