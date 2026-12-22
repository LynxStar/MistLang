using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// A ref struct may hold a field whose type is a ref struct (ref-structs Requirement 3.4). The alias <c>Span&lt;T&gt;</c>
/// writes its length as <c>unknown</c>, which names no storage: only the element decides whether a span stores one.
/// </summary>
[Trait("Tier", "1")]
public sealed class StorageTypeValidationTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("Span")]
    [InlineData("ReadOnlySpan")]
    public void ASpanStoresUnknownOnlyInItsElement(string name)
    {
        var definition = model.Type(name == "Span" ? WellKnownTypes.Span.Name : WellKnownTypes.ReadOnlySpan.Name);
        var integer = model.Type("Int32");

        Assert.False(StorageTypeValidation.ContainsUnknown(Constructed(definition, integer)));
        Assert.True(StorageTypeValidation.ContainsUnknown(Constructed(definition, UnknownType.Instance)));
        Assert.True(StorageTypeValidation.ContainsUnknown(Constructed(definition, Constructed(HandBuiltModel.Class("Box"), integer))));
    }

    [Fact]
    public void AnyOtherClosingStoresTheUnknownItIsWrittenWith()
    {
        var integer = model.Type("Int32");
        var span = Constructed(model.Type(WellKnownTypes.Span.Name), integer);

        Assert.True(StorageTypeValidation.ContainsUnknown(Constructed(HandBuiltModel.Struct("Ring"), integer)));
        Assert.False(StorageTypeValidation.ContainsUnknown(new TupleType([span, integer])));
        Assert.True(StorageTypeValidation.ContainsUnknown(new TupleType([span, UnknownType.Instance])));
    }

    private static ConstructedType Constructed(MistType definition, IMistType element)
    {
        return new ConstructedType(definition, [element, UnknownType.Instance]);
    }
}