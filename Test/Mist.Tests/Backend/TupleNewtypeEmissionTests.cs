using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class TupleNewtypeEmissionTests
{
    [Theory]
    [InlineData("Row", null, null)]
    [InlineData("Item1", null, null)]
    [InlineData("__Named_Label", "Label", null)]
    [InlineData("Row", null, "Item1")]
    public void EmitsNonCollidingNominalStorageAndBothCopyDirections(string name, string? label, string? parameterName)
    {
        var shapes = new GenericDefaultShapes();
        var type = new TupleNewtype(parameterName is null ? name : $"{name}<>", "Probe", null, null);
        IMistType firstType = shapes.Integer;
        if(parameterName is not null)
        {
            var parameter = new TypeParameter(parameterName, 0, type.Scope, type);
            type.TypeParametersList.Add(parameter);
            firstType = parameter;
        }

        var underlying = new TupleType([firstType, shapes.Integer]);
        ITupleType tuple = label is null ? underlying : new NamedTupleType(underlying, [label, null]);
        type.Shape = tuple;
        type.CloneSourceType = tuple;
        _ = HandBuiltModel.Conversion(type, type, tuple);
        _ = HandBuiltModel.Conversion(type, tuple, type, isImplicit: false);

        var writer = new CSharpWriter();
        TupleNewtypeEmitter.Emit(type, writer);
        var text = writer.ToString();

        var self = parameterName is null ? name : $"{name}<{parameterName}>";
        var elementType = parameterName ?? "int";
        var firstField = label is null ? "tuple\u03bbItem1" : $"tuple\u03bbNamed_{label}";
        var source = label is null ? $"({elementType}, int)" : $"({elementType} {label}, int)";
        Assert.Contains($"public struct {self}", text, StringComparison.Ordinal);
        Assert.Contains($"public {elementType} {firstField};", text, StringComparison.Ordinal);
        Assert.Contains("public int tuple\u03bbItem2;", text, StringComparison.Ordinal);
        Assert.Contains($"this.{firstField} = {firstField};", text, StringComparison.Ordinal);
        Assert.Contains($"explicit operator {self}({source} value) => new {self}(value.Item1, value.Item2);", text, StringComparison.Ordinal);
        Assert.Contains($"implicit operator {source}({self} value) => (value.{firstField}, value.tuple\u03bbItem2);", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void ANamedSlotKeepsItsStorageNameAcrossSpecializations(int width)
    {
        var shapes = new GenericDefaultShapes();
        var type = new TupleNewtype("Row<>", "Probe", null, null);
        var pack = new TypeParameter("T", 0, type.Scope, type) { PackKind = TypePackKind.Unbracketed };
        type.TypeParametersList.Add(pack);
        var tuple = new NamedTupleType(new TupleType([shapes.Integer, new SpreadType(pack), shapes.Integer]),
            ["Start", null, "Label"]);
        type.Shape = tuple;
        type.CloneSourceType = tuple;
        _ = HandBuiltModel.Conversion(type, type, tuple);
        _ = HandBuiltModel.Conversion(type, tuple, type, isImplicit: false);
        using var specialization = Monomorph.For(type.TypeParametersList, [width])!.Enter();
        var writer = new CSharpWriter();

        TupleNewtypeEmitter.Emit(type, writer);

        var text = writer.ToString();
        Assert.Contains("public int tuple\u03bbNamed_Label;", text);
        Assert.Contains($"value.Item{width + 2});", text);
        Assert.Contains("value.tuple\u03bbNamed_Label);", text);
    }
}