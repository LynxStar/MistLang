using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ClosedOperandDecisionTests
{
    private readonly HandBuiltModel built = new();
    private readonly TypeParameter item = new("T", 0, new Scope(null), declaringType: null);

    [Theory]
    [InlineData("T", "unknown", "object")]
    [InlineData("T?", "unknown", "object")]
    [InlineData("T[]", "unknown", "object")]
    [InlineData("T", "Base", "Base")]
    [InlineData("T", "T", null)]
    [InlineData("T", "String", null)]
    [InlineData("(T, int)", "(unknown, int)", "(object, int)")]
    [InlineData("Derived", "unknown", null)]
    public void AValueWrittenByAClosedParameter_IsCastWhereEveryArgumentReachesTheSlot(string written, string slot, string? expected)
    {
        var bound = HandBuiltModel.Class("Base");
        var argument = HandBuiltModel.Class("Derived", bound);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [argument]));

        Assert.Equal(expected, ClosedOperands.CastAt(Named(written), Named(slot)));

        IMistType Named(string name)
        {
            return name switch
            {
                "T" => item,
                "T?" => built.Interner.GetOrCreateUnionType([item, built.Type("Void")]),
                "T[]" => ArrayOf(item),
                "(T, int)" => new TupleType([item, built.Type("Int32")]),
                "(unknown, int)" => new TupleType([UnknownType.Instance, built.Type("Int32")]),
                "unknown" => UnknownType.Instance,
                "Base" => bound,
                "Derived" => argument,
                _ => built.Type(name),
            };
        }
    }

    [Fact]
    public void AValueWrittenByAParameterNoCopyCloses_IsLeftBare()
    {
        Assert.Null(ClosedOperands.CastAt(item, UnknownType.Instance));
        Assert.Null(ClosedOperands.CastAt(ArrayOf(item), UnknownType.Instance));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnArrayOfAParameterNotKnownToBeAReference_EntersAParamsCollectionAsOneElement(bool reference, bool element)
    {
        if(reference)
        {
            item.ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("Base")));
        }

        var collection = ArrayOf(UnknownType.Instance);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [built.Type("String")]));

        Assert.Same(element ? UnknownType.Instance : collection, ClosedOperands.Element(ArrayOf(item), collection));
    }

    private ConstructedType ArrayOf(IMistType element)
    {
        return new ConstructedType(built.Type("Array<,>"), [element, new UnknownValueType(built.Type("Int32"))]);
    }
}

[Trait("Tier", "2")]
public sealed class ClosedOperandEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly TypeParameter item = new("T", 0, new Scope(null), declaringType: null);
    private readonly SyntaxNode node = HandBuiltModel.Node();
    private readonly ClassType converted = HandBuiltModel.Class("Converted");

    public ClosedOperandEmissionTests()
    {
        BodyEmitter.ResetTemporaries();
        converted.CastOperatorsList.Add(HandBuiltModel.Conversion(converted, converted, built.Type("String")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnArgumentOfAMemberMistSeesOneOverloadOf_NamesTheSlotMistChose(bool projected)
    {
        var parameter = new Parameter("value", UnknownType.Instance);
        var callee = new Method("Append", built.Type("Void"), [parameter], new MemberModifiers { IsClrProjected = projected })
        {
            DeclaringType = HandBuiltModel.Class("Sink"),
        };
        var argument = Value(item);

        Assert.Equal("((object)(held))", Rendered(converted, (writer, diagnostics) =>
            BodyEmitter.EmitArgument(argument, parameter, UnknownType.Instance, writer, diagnostics, callee, [argument])));
    }

    [Fact]
    public void TextJoinedToAnEnum_AsksTheEnumForItsOwn()
    {
        var text = built.Type("String");
        var color = new EnumType("Color", "Probe", null, null, null) { UnderlyingType = built.Type("Int32"), Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
        var joined = new BinaryExpression(node, HandBuiltModel.Literal(text, "a"), BinaryOperatorKind.Add, Value(item), text);

        Assert.Equal("\"a\" + ((object)held)", Rendered(color, (writer, diagnostics) => writer.Append(BodyEmitter.Render(joined, diagnostics))));
    }

    [Fact]
    public void ASwitchArmOfAClosedParameter_IsWrittenAtTheTypeOfTheSwitch()
    {
        var text = built.Type("String");
        var choice = new SwitchExpression(node, new LocalReferenceExpression(node, new LocalVariable("flag", built.Type("Boolean"))),
            [
                new SwitchArm(node, new ComparisonPattern(node, built.Type("Boolean"), ComparisonKind.Equal, HandBuiltModel.Literal(built.Type("Boolean"), true)), null, Value(item)),
                new SwitchArm(node, new CatchAllPattern(node, built.Type("Boolean"), null), null, HandBuiltModel.Literal(text, "x")),
            ], UnknownType.Instance);

        Assert.Equal("flag switch { true => ((object)(held)), var _ => \"x\" }",
            Rendered(converted, (writer, diagnostics) => writer.Append(BodyEmitter.Render(choice, diagnostics))));
    }

    private LocalReferenceExpression Value(IMistType type)
    {
        return new LocalReferenceExpression(node, new LocalVariable("held", type));
    }

    private string Rendered(IMistType argument, Action<CSharpWriter, DiagnosticBag> emit)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [argument]));
        emit(writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}