using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class RefStructConcatenationDecisionTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType cursor = RefStruct("Cursor");

    [Theory]
    [InlineData("direct")]
    [InlineData("constructed")]
    [InlineData("refined")]
    public void AStringTakesNoRefStructOnEitherSide(string shape)
    {
        var operand = shape switch
        {
            "direct" => cursor,
            "constructed" => model.Interner.GetOrCreateConstructedType(GenericCursor().Definition, [model.Type("Int32")]),
            _ => (IMistType)HandBuiltModel.Refined(cursor, "Positive"),
        };

        Assert.Same(ProgramAnalysisDiagnostics.OperatorNotApplicable, Add(model.Type("String"), operand));
        Assert.Same(ProgramAnalysisDiagnostics.OperatorNotApplicable, Add(operand, model.Type("String")));
    }

    [Theory]
    [InlineData("explicit")]
    [InlineData("to-a-ref-struct")]
    [InlineData("into-the-ref-struct")]
    [InlineData("inherited")]
    [InlineData("int-and-bool")]
    [InlineData("int-and-a-union-holding-it")]
    public void AConversionThatGivesNoTextLeavesTheOperatorRefused(string declared)
    {
        var integer = model.Type("Int32");
        var operand = cursor;
        switch(declared)
        {
            case "explicit":
                _ = HandBuiltModel.Conversion(cursor, cursor, integer, isImplicit: false);
                break;

            case "to-a-ref-struct":
                _ = HandBuiltModel.Conversion(cursor, cursor, RefStruct("Window"));
                break;

            case "into-the-ref-struct":
                _ = HandBuiltModel.Conversion(cursor, integer, cursor);
                break;

            case "inherited":
                _ = HandBuiltModel.Conversion(cursor, cursor, integer);
                operand = RefStruct("Derived", cursor);
                break;

            default:
                _ = HandBuiltModel.Conversion(cursor, cursor, integer);
                _ = HandBuiltModel.Conversion(cursor, cursor, declared == "int-and-bool"
                    ? model.Type("Boolean") : model.Interner.GetOrCreateUnionType([integer, model.Type("String")]));
                break;
        }

        Assert.Same(ProgramAnalysisDiagnostics.OperatorNotApplicable, Add(model.Type("String"), operand));
    }

    [Theory]
    [InlineData("int")]
    [InlineData("union")]
    [InlineData("int-and-long")]
    [InlineData("int-and-optional-int")]
    [InlineData("derived-and-base")]
    [InlineData("optional-derived-and-base")]
    public void ARefStructsOwnConversionGivesItText(string declared)
    {
        var integer = model.Type("Int32");
        var none = model.Type("Void");
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        IMistType[] targets = declared switch
        {
            "int" => [integer],
            "union" => [model.Interner.GetOrCreateUnionType([integer, model.Type("String")])],
            "int-and-long" => [integer, model.Type("Int64")],
            "int-and-optional-int" => [integer, model.Interner.GetOrCreateUnionType([integer, none])],
            "derived-and-base" => [dog, animal],
            _ => [model.Interner.GetOrCreateUnionType([dog, none]), animal],
        };

        foreach(var target in targets)
        {
            _ = HandBuiltModel.Conversion(cursor, cursor, target);
        }

        Assert.Null(Add(model.Type("String"), cursor));
        Assert.Null(Add(cursor, model.Type("String")));
    }

    [Fact]
    public void AClosedGenericRefStructReadsItsConversionThroughItsArguments()
    {
        var (definition, parameter) = GenericCursor();
        _ = HandBuiltModel.Conversion(definition, model.Interner.GetOrCreateConstructedType(definition, [parameter]), parameter);

        Assert.Null(Add(model.Type("String"), model.Interner.GetOrCreateConstructedType(definition, [model.Type("Int32")])));
    }

    [Fact]
    public void ARefStructsDeclaredOperatorIsStillSelected()
    {
        var text = model.Type("String");
        cursor.OperatorsList.Add(new Operator(OperatorKind.Plus, text, [new Parameter("left", text), new Parameter("right", cursor)],
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = cursor,
        });

        Assert.Null(Add(text, cursor));
    }

    [Fact]
    public void APlainStructKeepsItsText()
    {
        Assert.Null(Add(model.Type("String"), HandBuiltModel.Struct("Point")));
    }

    private MistDiagnostic? Add(IMistType left, IMistType right)
    {
        return OperatorDecision.Binary(BinaryOperatorKind.Add, left, right, type => model.Type(type.Name));
    }

    private static (StructType Definition, TypeParameter Parameter) GenericCursor()
    {
        var definition = RefStruct("Cursor");
        var parameter = new TypeParameter("T", 0, definition.Scope, definition);
        definition.TypeParametersList.Add(parameter);
        return (definition, parameter);
    }

    private static StructType RefStruct(string name, MistType? baseType = null)
    {
        return new StructType(name, "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true }, BaseType = baseType };
    }
}