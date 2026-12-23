using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class OperatorChainTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private readonly HandBuiltModel built = new();
    private readonly Dictionary<string, IMistType> types;

    public OperatorChainTests()
    {
        var (integer, text) = (built.Type("Int32"), built.Type("String"));
        var word = Newtype("Word", text);
        var plain = Enum("Plain", integer);
        types = new Dictionary<string, IMistType>
        {
            ["int"] = integer,
            ["long"] = built.Type("Int64"),
            ["string"] = text,
            ["string?"] = built.Interner.GetOrCreateUnionType([text, built.Type("Void")]),
            ["int|string"] = built.Interner.GetOrCreateUnionType([integer, text]),
            ["Word"] = word,
            ["Plain"] = plain,
            ["Words"] = Enum("Words", word),
            ["Nested"] = Enum("Nested", plain),
            ["Mixed"] = Enum("Mixed", built.Interner.GetOrCreateUnionType([integer, text])),
            ["unknown"] = UnknownType.Instance,
        };
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Words", "string", "Word")]
    [InlineData("Words", "string?", "Word")]
    [InlineData("Words", "int|string", "Word,String")]
    [InlineData("Nested", "int", "Plain")]
    [InlineData("Nested", "long", "Plain")]
    [InlineData("Nested", "int|string", "Plain,Int32")]
    [InlineData("Plain", "int|string", "Int32")]
    [InlineData("Words", "Word", "")]
    [InlineData("Words", "Words", "")]
    [InlineData("Words", "unknown", "")]
    [InlineData("Plain", "int", "")]
    [InlineData("Plain", "long", "")]
    [InlineData("Mixed", "int|string", "")]
    [InlineData("Plain", "string", "")]
    [InlineData("Word", "string", "")]
    public void OnlyAChainOfOperatorsIsWrittenOutAndItsLastStepIsLeftToTheTarget(string from, string to, string steps)
    {
        Assert.Equal(steps, string.Join(",", OperatorChains.Steps(types[from], types[to]).Select(step => step.Name)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Words", "string", "((string)((Probe.Word)(value)))")]
    [InlineData("Nested", "int", "((int)((Probe.Plain)(value)))")]
    [InlineData("Plain", "int", "((int)(value))")]
    public void ACastWritesEachStep(string from, string to, string expected)
    {
        Assert.Equal(expected, Render(new CastExpression(HandBuiltModel.Node(), Value(from), types[to], [], types[to])));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASlotTakesAValueThroughEachStep()
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitBlock(
            HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("text", types["string"]), Value("Words"))), [], writer, diagnostics);

        Assert.Contains("string text = ((Probe.Word)value);", writer.ToString(), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private LocalReferenceExpression Value(string type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", types[type]));
    }

    private static string Render(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var rendered = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return rendered;
    }

    private static ClassType Newtype(string name, ConcreteType source)
    {
        var type = HandBuiltModel.Class(name);
        type.Assembly = Source;
        type.CloneSource = source;
        type.CloneSourceType = source;
        type.CastOperatorsList.Add(new CastOperator(source, new Parameter("value", type), true, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
            CopiesClone = true,
        });
        return type;
    }

    private static EnumType Enum(string name, IMistType underlying)
    {
        var type = HandBuiltModel.Enum(name, underlying);
        type.Assembly = Source;
        return type;
    }
}