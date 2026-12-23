using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A union converts to every union that covers it (type-unions 6.2), and C# is told so by an operator on a carrier,
/// so one missing leaves a valid program to the C# compiler.
/// </summary>
[Trait("Tier", "2")]
public sealed class UnionCarrierWideningTests
{
    private readonly HandBuiltRefinements model = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AUnionSharingItsCarrierWithAnother_WidensWhicheverTheCarrierIsEmittedFrom(bool plainLast)
    {
        var text = new HandBuiltModel().Type("String");
        var dog = HandBuiltModel.Class("Dog");
        var adult = model.Refine(model.Int, ComparisonKind.GreaterThanOrEqual, 18L, "Adult");
        var plain = new UnionType([model.Int, text]);
        UnionType[] refined = [new([adult, text]), new([adult, text, dog]), new([adult, text, new HandBuiltModel().Type("Void")])];

        var emitted = Emit(plainLast ? [.. refined, plain] : [plain, .. refined]);

        Assert.Contains("implicit operator Union_Dog_Int32_String(Union_Int32_String value)", emitted);
        Assert.Contains("implicit operator Union_Int32_String_Void(Union_Int32_String value)", emitted);
        Assert.Contains("internal Union_Int32_String WithoutVoid()", emitted);
    }

    [Fact]
    public void AUnionWidenedThroughAnotherSpelling_KeepsTheTagsOfTheCarrierAsEmitted()
    {
        var built = new HandBuiltModel();
        var adult = model.Refine(model.Int, ComparisonKind.GreaterThanOrEqual, 18L, "Adult");
        var text = built.Type("String");
        var flag = built.Type("Boolean");

        var emitted = Emit([new([adult, text]), new([adult, text, flag]), new([flag, model.Int, text])]);

        Assert.Contains("public bool IsInt32 => _tag == 2;", emitted);
        Assert.Contains("new Union_Boolean_Int32_String(2, value.AsInt32)", emitted);
        Assert.Contains("new Union_Boolean_Int32_String(3, value.AsString)", emitted);
    }

    private static string Emit(IReadOnlyList<UnionType> unions)
    {
        var writer = new CSharpWriter();
        using var oblivious = TypeNameEmitter.Oblivious();
        using var carriers = UnionCarriers.Enter(unions);
        UnionCarriers.EmitGlobal(writer);
        return writer.ToString().ReplaceLineEndings("\n");
    }
}