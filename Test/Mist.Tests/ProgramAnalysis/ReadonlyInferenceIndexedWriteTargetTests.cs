using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// <see cref="ReadonlyInference.IndexedWriteTargetName"/> names the storage that an indexed write in a readonly
/// context is rooted in. The readonly rule reports that name in MIST0256 ("Cannot write through an index into
/// '{receiver}'"). The name is the field, or <c>this</c>, at the root of the receiver chain, followed through
/// property reads, extension-property reads and nested indexing, because that is the storage the write reaches
/// (purity Requirement 11.1 counts a write through anything the context does not own). A chain rooted in neither
/// one has no name.
/// </summary>
[Trait("Tier", "1")]
public sealed class ReadonlyInferenceIndexedWriteTargetTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType rack = HandBuiltModel.Class("Rack");
    private readonly ClassType integer;
    private readonly Field cells;
    private readonly Property inner;

    public ReadonlyInferenceIndexedWriteTargetTests()
    {
        integer = model.Type("Int32");
        cells = new Field("cells", rack, default, default) { DeclaringType = rack };
        rack.FieldsList.Add(cells);
        inner = new Property("Inner", rack, default) { Getter = new PropertyAccessor { IsAuto = true }, DeclaringType = rack };
        rack.PropertiesList.Add(inner);
    }

    [Theory]
    [InlineData("property-of-a-field", "cells")]
    [InlineData("extension-property-of-this", "this")]
    [InlineData("element-of-an-element-of-a-field", "cells")]
    [InlineData("property-of-a-parameter", null)]
    public void AnIndexedWriteIsNamedByTheFieldOrThisItsReceiverChainIsRootedIn(string receiver, string? expected)
    {
        var field = new FieldReferenceExpression(HandBuiltModel.Node(), cells);
        Expression indexed = receiver switch
        {
            "property-of-a-field" => Inner(field),
            "extension-property-of-this" => new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), rack), inner, "RackExtensions", rack),
            "element-of-an-element-of-a-field" => Element(field),
            _ => Inner(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("r", rack) { Parameter = new Parameter("r", rack) })),
        };

        Assert.Equal(expected, ReadonlyInference.IndexedWriteTargetName(Element(indexed)));
    }

    private MemberAccessExpression Inner(Expression receiver)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, inner.Name, rack, member: new PropertyResult(inner, rack, []));
    }

    private IndexExpression Element(Expression receiver)
    {
        return new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(integer, 0L), rack);
    }
}