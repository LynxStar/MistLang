using System.Text.RegularExpressions;

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSpellingWithinTheWiderUnion_HasTheOperatorAndAnotherConvertsWhereItIsUsed(bool plainLast)
    {
        const string wider = "Union_Int32_Int64_String";
        var text = new HandBuiltModel().Type("String");
        var adult = model.Refine(model.Int, ComparisonKind.GreaterThanOrEqual, 18L, "Adult");
        var plain = new UnionType([model.Int, text]);
        var refined = new UnionType([adult, text]);
        var wide = new UnionType([adult, new StructType("Int64", "Standard", null, null, null), text]);
        UnionType[] unions = plainLast ? [wide, refined, plain] : [plain, wide, refined];

        Assert.Contains(
            $"implicit operator {wider}(Union_Int32_String value)\n        => value.IsInt32 ? new {wider}(1, value.AsInt32) : new {wider}(3, value.AsString);",
            Emit(unions));
        Assert.Equal($"{wider} x = held;", Declared(unions, wide, refined));
        Assert.Equal(
            $"{wider} x = (held is var __e1 ? __e1.IsInt32 ? ({wider})((long)__e1.AsInt32) : ({wider})(__e1.AsString) : default);",
            Declared(unions, wide, plain));
    }

    [Fact]
    public void TwoSpellingsOfOneCarrier_ConvertOnlyWhereAConstituentReachesAnotherArm()
    {
        const string shared = "Union_Int32_Int64_String";
        var text = new HandBuiltModel().Type("String");
        var number = new StructType("Int64", "Standard", null, null, null);
        var plain = new UnionType([model.Int, number, text]);
        var refined = new UnionType([model.Refine(model.Int, ComparisonKind.GreaterThanOrEqual, 18L, "Adult"), number, text]);
        UnionType[] unions = [plain, refined];

        Assert.Equal(
            $"{shared} x = (held is var __e1 ? __e1.IsInt32 ? ({shared})((long)__e1.AsInt32) : __e1.IsInt64 ? ({shared})(__e1.AsInt64) : ({shared})(__e1.AsString) : default);",
            Declared(unions, refined, plain));
        Assert.Equal($"{shared} x = held;", Declared(unions, plain, refined));
        Assert.Equal($"{shared} x = held;", Declared(unions, refined, new UnionType([.. refined.Constituents])));
    }

    [Fact]
    public void AConstituentReachingAWiderOne_EntersItsArm()
    {
        var built = new HandBuiltModel();
        var text = built.Type("String");
        var animal = HandBuiltModel.Class("Animal");

        var emitted = Emit([new([HandBuiltModel.Class("Dog", animal), text]), new([animal, text])]);

        Assert.Contains(
            "implicit operator Union_Animal_String(Union_Dog_String value)\n        => value.IsDog ? new Union_Animal_String(1, value.AsDog) : new Union_Animal_String(2, value.AsString);",
            emitted);
        Assert.DoesNotContain("implicit operator Union_Dog_String(Union_Animal_String value)", emitted);
    }

    [Fact]
    public void AConstituentReachingSeveral_EntersTheMostSpecific()
    {
        var text = new HandBuiltModel().Type("String");
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);

        var emitted = Emit([new([HandBuiltModel.Class("Puppy", dog), text]), new([animal, dog, text])]);

        Assert.Contains("value.IsPuppy ? new Union_Animal_Dog_String(2, value.AsPuppy)", emitted);
    }

    [Fact]
    public void AConstituentReachingNothingInTheWiderUnion_GetsNoOperator()
    {
        var text = new HandBuiltModel().Type("String");

        var emitted = Emit([new([HandBuiltModel.Class("Rock"), text]), new([HandBuiltModel.Class("Animal"), text])]);

        Assert.DoesNotContain("(Union_Rock_String value)", emitted);
        Assert.DoesNotContain("(Union_Animal_String value)", emitted);
    }

    [Fact]
    public void AConstituentReachingAMoreAccessibleUnion_IsConvertedByTheNarrowerCarrier()
    {
        var text = Shared("String");
        var animal = Shared("Animal");
        var dog = new ClassType("Dog", "Probe", new Scope(null), null, null)
        {
            BaseType = animal,
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Internal }
        };

        var emitted = Emit([new([animal, text]), new([dog, text])]);

        var narrower = emitted[emitted.IndexOf("struct Union_Dog_String", StringComparison.Ordinal)..];
        Assert.Contains("implicit operator Union_Animal_String(Union_Dog_String value)", narrower);
        _ = Assert.Single(Regex.Matches(emitted, "implicit operator Union_Animal_String\\(Union_Dog_String value\\)"));
    }

    private static ClassType Shared(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
    }

    private static string Declared(IReadOnlyList<UnionType> unions, UnionType slot, UnionType held)
    {
        var writer = new CSharpWriter();
        using var carriers = UnionCarriers.Enter(unions);
        BodyEmitter.ResetTemporaries();
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", held));
        BodyEmitter.EmitStatement(new LocalDeclarationStatement(new LocalVariable("x", slot), value), writer, new DiagnosticBag());
        return writer.ToString().Trim();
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