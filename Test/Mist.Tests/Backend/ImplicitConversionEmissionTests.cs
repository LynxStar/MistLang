using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ImplicitConversionEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private readonly HandBuiltModel built = new();
    private readonly Storm.Runtime.SyntaxNode node = HandBuiltModel.Node();
    private readonly ClassType level = Class("Level");
    private readonly EnumType priority;
    private readonly IMistType integer;
    private readonly IMistType text;
    private readonly IMistType regex;

    public ImplicitConversionEmissionTests()
    {
        integer = built.Type("Int32");
        text = built.Type("String");
        regex = built.Type("Regex");
        priority = HandBuiltModel.Enum("Priority", integer);
        priority.Assembly = Source;
    }

    [Fact]
    public void AnOperandReachingTheParameterByALosslessStepIsCastToTheParameterFirst()
    {
        var initializer = ToLevel(Local("priority", priority));
        var declaration = new LocalDeclarationStatement(new LocalVariable("level", level), initializer);

        Assert.Equal("global::Probe.Level level = ((global::Probe.Level)((int)(priority)));", Emit(declaration));
    }

    [Theory]
    [InlineData("array")]
    [InlineData("tuple")]
    [InlineData("fallback")]
    [InlineData("switch")]
    [InlineData("initializer")]
    [InlineData("index")]
    [InlineData("operator")]
    [InlineData("lambda")]
    public void EachExpressionPathKeepsTheConversionToTheParameter(string site)
    {
        var boolean = built.Type("Boolean");
        var panel = Class("Panel");
        var operand = new LocalVariable("priority", priority);
        var conversion = ToLevel(new LocalReferenceExpression(node, operand));
        var tuple = new TupleType([level, integer]);
        var one = HandBuiltModel.Literal(integer, 1);
        var flag = Local("flag", boolean);
        var array = new ConstructedType(built.Type("Array<,>"), [level, new UnknownValueType(integer)]);
        Expression expression = site switch
        {
            "array" => new ArrayLiteralExpression(node, level, [conversion], array),
            "tuple" => new TupleLiteralExpression(node, [conversion, one], [null, null], tuple),
            "fallback" => new CoalesceExpression(node, Local("maybe", new UnionType([level, built.Type("Void")])), conversion, level),
            "switch" => new SwitchExpression(node, flag, [new SwitchArm(node, new CatchAllPattern(node, boolean, null), null, conversion)], level),
            "initializer" => new NewExpression(node, panel, [], null, [new ObjectInitializerAssignment(node, "Needle", conversion, level)], []),
            "index" => new IndexExpression(node, Local("panel", panel), conversion, integer) { ParameterType = level },
            "operator" => new BinaryExpression(node, New(level), BinaryOperatorKind.Add, conversion, integer),
            "lambda" => new LambdaExpression(node, [operand], conversion, null, false, new FunctionType([priority], level)),
            _ => throw new ArgumentOutOfRangeException(nameof(site)),
        };

        Assert.Contains("((global::Probe.Level)((int)(priority)))", Emit(expression), StringComparison.Ordinal);
    }

    [Fact]
    public void AForeachWhoseElementConvertsReadsTheElementAndDeclaresTheVariableFromIt()
    {
        var array = new ConstructedType(built.Type("Array<,>"), [priority, new UnknownValueType(integer)]);
        var loop = new ForEachStatement(new LocalVariable("each", level), Local("priorities", array),
            HandBuiltModel.Block(), ToLevel(Local("element", priority)));

        Assert.Matches(@"foreach \(global::Probe\.Priority (__element\d+) in priorities\)\s*\{\s*global::Probe\.Level each = \(\(global::Probe\.Level\)\(\(int\)\(\1\)\)\);", Emit(loop));
    }

    [Fact]
    public void ADeconstructionWhoseElementConvertsReadsEachElementOfOneEvaluation()
    {
        var tuple = new TupleType([priority, integer]);
        var deconstruction = new TupleDeconstructionStatement([new LocalVariable("first", level), new LocalVariable("second", integer)],
            Local("pair", tuple), [ToLevel(Local("element", priority)), null]);

        Assert.Matches(@"\(global::Probe\.Priority, int\) (__tuple\d+) = pair;\s*global::Probe\.Level first = \(\(global::Probe\.Level\)\(\(int\)\(\1\.Item1\)\)\);\s*int second = \1\.Item2;", Emit(deconstruction));
    }

    [Fact]
    public void AFieldInitializerUsesTheBoundConversion()
    {
        var panel = Class("Panel");
        var current = new Method("Current", priority, [], new MemberModifiers { IsStatic = true }) { DeclaringType = panel };
        var field = new Field("Kept", level, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = panel,
            Initializer = ToLevel(Call(current, [])),
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        FieldEmitter.Emit(field, inReadonlyType: false, writer, diagnostics);

        Assert.Contains("((global::Probe.Level)((int)(global::Probe.Panel.Current())))", writer.ToString(), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AConversionIntoACloneCanLeaveItThroughTheAssignment()
    {
        var point = HandBuiltModel.Struct("Point");
        point.Assembly = Source;
        var position = HandBuiltModel.Struct("Position");
        position.Assembly = Source;
        position.CloneSource = point;
        position.CloneSourceType = point;
        var beacon = Class("Beacon");
        var operand = New(beacon);
        var conversion = Convert(operand, beacon, beacon, position, point);

        Assert.Equal("global::Probe.Point p = ((global::Probe.Position)(new global::Probe.Beacon()));",
            Emit(new LocalDeclarationStatement(new LocalVariable("p", point), conversion)));
    }

    [Fact]
    public void AnOperatorResultEntersTheCarrier()
    {
        var tally = Class("Tally");
        var carrier = new UnionType([integer, text]);
        var conversion = Convert(New(tally), tally, tally, integer, carrier);

        Assert.Contains("((int)(new global::Probe.Tally()))", Emit(conversion), StringComparison.Ordinal);
    }

    [Fact]
    public void AClosedGenericConversionSpellsTheOperandAtItsClosedParameterType()
    {
        var definition = Class("Box<>");
        var wide = built.Type("Int64");
        var parameter = DeclarationFragments.Parameter(definition, definition.Scope, "T");
        var box = new ConstructedType(definition, [wide]);
        var operation = HandBuiltModel.Conversion(definition, parameter, new ConstructedType(definition, [parameter]));
        var conversion = new ImplicitConversionExpression(node, HandBuiltModel.Literal(integer, 5), box,
            [new ConversionFunction(operation, wide, box)]);

        Assert.Equal("global::Probe.Box<long> widened = ((global::Probe.Box<long>)((long)(5)));",
            Emit(new LocalDeclarationStatement(new LocalVariable("widened", box), conversion)));
    }

    [Fact]
    public void ARegexWhereAStringIsExpectedReadsItsPatternAtEverySite()
    {
        var cast = HandBuiltModel.Conversion((ConcreteType)regex, regex, text, isIntrinsic: true);
        var pattern = Local("pattern", regex);
        var conversion = new ImplicitConversionExpression(node, pattern, text, [new ConversionFunction(cast, regex, text)]);
        var destination = new LocalVariable("declared", text);
        var sink = Class("Sink");
        var length = new Method("Length", integer, [new Parameter("text", text)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = sink,
        };

        Assert.Equal("string declared = (pattern).ToString();", Emit(new LocalDeclarationStatement(destination, conversion)));
        Assert.Equal("assigned = (pattern).ToString()", Emit(new AssignmentExpression(node, Local("assigned", text), conversion, text)));
        Assert.Equal("global::Probe.Sink.Length((pattern).ToString())", Emit(Call(length, [conversion])));
        Assert.Equal("return (pattern).ToString();", Emit(new ReturnStatement(conversion, text)));
    }

    [Fact]
    public void ARegexStepBesideADeclaredOperatorReadsThePatternOnItsSideOfTheCall()
    {
        var label = Class("Label");
        var pattern = Class("Pattern");
        var toLabel = Convert(Local("pattern", regex), label, text, label, label);
        var toRegex = Convert(New(pattern), pattern, pattern, regex, text);

        Assert.Equal("((global::Probe.Label)((pattern).ToString()))", Emit(toLabel));
        Assert.Equal("(((global::System.Text.RegularExpressions.Regex)(new global::Probe.Pattern()))).ToString()", Emit(toRegex));
    }

    private ImplicitConversionExpression ToLevel(Expression operand)
    {
        return Convert(operand, level, integer, level, level);
    }

    private ImplicitConversionExpression Convert(Expression operand, ConcreteType owner, IMistType parameter, IMistType result, IMistType target)
    {
        var conversion = HandBuiltModel.Conversion(owner, parameter, result);
        return new ImplicitConversionExpression(node, operand, target, [new ConversionFunction(conversion, parameter, result)]);
    }

    private InvocationExpression Call(Method method, IReadOnlyList<Expression> arguments)
    {
        var receiver = new TypeReferenceExpression(node, method.DeclaringType!);
        var member = new MemberAccessExpression(node, receiver, method.Name, method.ReturnType);
        return new InvocationExpression(node, member, arguments, method.ReturnType, method, method.ParametersList.ConvertAll(parameter => parameter.Type));
    }

    private LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(node, new LocalVariable(name, type));
    }

    private NewExpression New(IMistType type)
    {
        return new NewExpression(node, type, [], null, [], []);
    }

    private static ClassType Class(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.Assembly = Source;
        return type;
    }

    private static string Emit(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return emitted;
    }

    private static string Emit(Statement statement)
    {
        BodyEmitter.ResetTemporaries();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitStatement(statement, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}