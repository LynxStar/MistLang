using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.Semantics;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownClosingCarrierTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType box = UnknownViewDecisionTests.Generic("Box<>", null, "T");

    [Fact]
    public void AConstituentClosedWithUnknown_EntersThroughAFactoryAndIsReadByAskingTheObject()
    {
        var closed = new ConstructedType(box, [UnknownType.Instance]);
        var union = new UnionType([closed, model.Type("Int32")]);
        var name = UnionCarrierNames.CarrierName(union);

        var carrier = Carrier(union);

        Assert.True(UnionCarrierEmitter.IsDeclarable(union));
        Assert.DoesNotContain($"operator {name}(dynamic", carrier, StringComparison.Ordinal);
        Assert.DoesNotContain("is dynamic", carrier, StringComparison.Ordinal);
        Assert.Contains($"public static {name} {UnionCarrierNames.EntryFactory(closed, union)}(dynamic value)", carrier, StringComparison.Ordinal);
        Assert.Contains("=> MistǀUnknownClosing.Is(_value, typeof(Probe.Box<object>)) ? (dynamic)_value : null;", carrier, StringComparison.Ordinal);
        Assert.Contains($"public static implicit operator {name}(int value)", carrier, StringComparison.Ordinal);
        Assert.EndsWith($".{UnionCarrierNames.EntryFactory(closed, union)}", $".{UnionEntry.Factory(new ConstructedType(box, [model.Type("String")]), union)}", StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownSlotKeptAsACSharpParameter_IsAskedWithAStandInThatMeetsItsConstraint()
    {
        var cell = UnknownViewDecisionTests.Generic("Cell<,>", null, "T");
        cell.TypeParametersList.Add(new TypeParameter("N", 1, cell.Scope, cell) { IsDependent = true, Domain = model.Type("Int32") });
        var union = new UnionType([new ConstructedType(cell, [UnknownType.Instance, UnknownType.Instance]), model.Type("Int32")]);
        UnknownClosings.Reset();

        Assert.Contains("typeof(Probe.Cell<object, MistǀUnknownClosing.AnyIntegral>)", Carrier(union), StringComparison.Ordinal);

        var runtime = new CSharpWriter();
        UnknownClosings.Emit(runtime);
        Assert.Contains("public readonly struct AnyIntegral : IConstIntegral", runtime.ToString(), StringComparison.Ordinal);
        Assert.Contains("asked.DeclaringType == typeof(MistǀUnknownClosing)", runtime.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AMemberReadUnderANegation_IsComposedOutsideThePattern()
    {
        var closed = new ConstructedType(box, [UnknownType.Instance]);
        var count = new Field("Count", model.Type("Int32"), default, default);
        var read = new PropertySubpattern(HandBuiltModel.Node(), count.Name, new CatchAllPattern(HandBuiltModel.Node(), count.Type, null), count.Type, new FieldResult(count, box, []));
        var test = new TypeTestPattern(HandBuiltModel.Node(), closed, null, closed);

        Assert.True(BooleanPatternConditions.ContainsCondition(new PropertyPattern(HandBuiltModel.Node(), closed, [read], typeTest: test), closed, closed));
        Assert.False(BooleanPatternConditions.ContainsCondition(new PropertyPattern(HandBuiltModel.Node(), closed, [], typeTest: test), closed, closed));
    }

    [Fact]
    public void AConstituentClosedWithAKnownType_KeepsItsConversionAndPattern()
    {
        var union = new UnionType([new ConstructedType(box, [model.Type("String")]), model.Type("Int32")]);

        var carrier = Carrier(union);

        Assert.Contains($"public static implicit operator {UnionCarrierNames.CarrierName(union)}(Probe.Box<string> value)", carrier, StringComparison.Ordinal);
        Assert.Contains("_value is Probe.Box<string> matched ? matched : null", carrier, StringComparison.Ordinal);
    }

    private static string Carrier(UnionType union)
    {
        var writer = new CSharpWriter();
        using var oblivious = TypeNameEmitter.Oblivious();
        UnionCarrierEmitter.Emit(UnionCarrierNames.CarrierName(union), union, new Dictionary<string, UnionType>(), writer);
        return writer.ToString();
    }
}