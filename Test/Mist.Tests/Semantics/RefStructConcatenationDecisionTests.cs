using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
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
    [InlineData("inherited-optional-string")]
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
                _ = HandBuiltModel.Conversion(cursor, cursor, Optional(model.Type("String")));
                operand = RefStruct("Derived", cursor);
                break;
        }

        Assert.Same(ProgramAnalysisDiagnostics.OperatorNotApplicable, Add(model.Type("String"), operand));
    }

    [Theory]
    [InlineData("int")]
    [InlineData("union")]
    [InlineData("int", "long")]
    [InlineData("int", "int?")]
    [InlineData("int", "nint")]
    [InlineData("Dog", "Animal")]
    [InlineData("Dog?", "Animal")]
    [InlineData("Dog", "Cat", "Animal")]
    [InlineData("string?", "int")]
    [InlineData("string?", "bool")]
    [InlineData("string?", "Dog")]
    [InlineData("string?", "int", "uint")]
    public void ARefStructsOwnConversionGivesItText(params string[] targets)
    {
        Declare(targets);

        Assert.Null(Add(model.Type("String"), cursor));
        Assert.Null(Add(cursor, model.Type("String")));
    }

    [Theory]
    [InlineData("int", "bool")]
    [InlineData("int", "union")]
    [InlineData("int", "uint")]
    [InlineData("Dog", "Cat")]
    [InlineData("Dog", "Dog[]")]
    [InlineData("int[]", "string[]")]
    [InlineData("int[]", "long[]")]
    [InlineData("int[]", "unknown[]")]
    [InlineData("Dog[]", "Cat[]")]
    [InlineData("func<int>", "func<long>")]
    [InlineData("func<int>", "func<unknown>")]
    [InlineData("Point", "Derived")]
    [InlineData("Point?", "Derived")]
    [InlineData("(Derived, int)", "(Shape, int)")]
    [InlineData("Dog[]", "Animal[]")]
    [InlineData("Dog[]", "Animal[]?")]
    [InlineData("Dog[][]", "Animal[][]")]
    [InlineData("Dog[]", "unknown[]")]
    [InlineData("func<Dog>", "func<Animal>")]
    [InlineData("func<Animal, int>", "func<Dog, int>")]
    [InlineData("(Dog[], int)", "(Animal[], int)")]
    [InlineData("(Derived, int)", "(Point, int)")]
    public void ConversionsWithoutAProvenOrderLeaveTheOperatorRefused(params string[] targets)
    {
        Declare(targets);

        Assert.Same(ProgramAnalysisDiagnostics.OperatorNotApplicable, Add(model.Type("String"), cursor));
    }

    [Fact]
    public void AClosingThatRepeatsATargetLeavesTheOperatorRefused()
    {
        var (definition, parameter) = GenericCursor();
        var open = model.Interner.GetOrCreateConstructedType(definition, [parameter]);
        _ = HandBuiltModel.Conversion(definition, open, parameter);
        _ = HandBuiltModel.Conversion(definition, open, model.Type("Int32"));

        Assert.Same(
            ProgramAnalysisDiagnostics.OperatorNotApplicable,
            Add(model.Type("String"), model.Interner.GetOrCreateConstructedType(definition, [model.Type("Int32")])));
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

    private void Declare(string[] targets)
    {
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var cat = HandBuiltModel.Class("Cat", animal);
        var shape = new AbstractType("Shape", "Probe", new Scope(null), null, null);
        var point = HandBuiltModel.Struct("Point");
        point.BaseAbstractTypes.Add(shape);
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = point;
        var integer = model.Type("Int32");
        var types = new Dictionary<string, IMistType>
        {
            ["int"] = integer,
            ["uint"] = model.Type("UInt32"),
            ["long"] = model.Type("Int64"),
            ["nint"] = new StructType("IntPtr", "System", new Scope(null), null, null),
            ["bool"] = model.Type("Boolean"),
            ["string"] = model.Type("String"),
            ["unknown"] = UnknownType.Instance,
            ["union"] = model.Interner.GetOrCreateUnionType([integer, model.Type("String")]),
            ["Dog"] = dog,
            ["Cat"] = cat,
            ["Animal"] = animal,
            ["Shape"] = shape,
            ["Point"] = point,
            ["Derived"] = derived,
            ["func<Animal, int>"] = model.Interner.GetOrCreateFunctionType([animal], integer),
            ["func<Dog, int>"] = model.Interner.GetOrCreateFunctionType([dog], integer),
            ["(Dog[], int)"] = model.Interner.GetOrCreateTupleType([ArrayOf(dog), integer]),
            ["(Animal[], int)"] = model.Interner.GetOrCreateTupleType([ArrayOf(animal), integer]),
            ["(Point, int)"] = model.Interner.GetOrCreateTupleType([point, integer]),
            ["(Derived, int)"] = model.Interner.GetOrCreateTupleType([derived, integer]),
            ["(Shape, int)"] = model.Interner.GetOrCreateTupleType([shape, integer]),
        };

        foreach(var target in targets)
        {
            _ = HandBuiltModel.Conversion(cursor, cursor, named(target));
        }

        IMistType named(string target)
        {
            return types.TryGetValue(target, out var type) ? type
                : target.EndsWith('?') ? Optional(named(target[..^1]))
                : target.EndsWith("[]", StringComparison.Ordinal) ? ArrayOf(named(target[..^2]))
                : model.Interner.GetOrCreateFunctionType([], named(target["func<".Length..^1]));
        }
    }

    private IMistType Optional(IMistType type)
    {
        return model.Interner.GetOrCreateUnionType([type, model.Type("Void")]);
    }

    private IMistType ArrayOf(IMistType element)
    {
        return model.Interner.GetOrCreateConstructedType(model.Type(WellKnownTypes.Array.Name), [element]);
    }

    private MistDiagnostic? Add(IMistType left, IMistType right)
    {
        return OperatorDecision.Binary(BinaryOperatorKind.Add, left, right, type => model.Type(type.Name), model.Interner);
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