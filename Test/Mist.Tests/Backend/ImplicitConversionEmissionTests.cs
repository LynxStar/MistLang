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
    private readonly EnumType day;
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
        day = HandBuiltModel.Enum("Day", integer);
        day.Assembly = new MistAssembly("Clr", MistAssemblyKind.Ambient);
    }

    [Fact]
    public void AnOperandReachingTheParameterByALosslessStepIsCastToTheParameterFirst()
    {
        var initializer = ToLevel(Local("priority", priority));
        var declaration = new LocalDeclarationStatement(new LocalVariable("level", level), initializer);

        Assert.Equal("Probe.Level level = ((Probe.Level)((int)(priority)));", Emit(declaration));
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

        Assert.Contains("((Probe.Level)((int)(priority)))", Emit(expression), StringComparison.Ordinal);
    }

    [Fact]
    public void AForeachWhoseElementConvertsReadsTheElementAndDeclaresTheVariableFromIt()
    {
        var array = new ConstructedType(built.Type("Array<,>"), [priority, new UnknownValueType(integer)]);
        var loop = new ForEachStatement(new LocalVariable("each", level), Local("priorities", array),
            HandBuiltModel.Block(), ToLevel(Local("element", priority)));

        Assert.Matches(@"foreach \(Probe\.Priority (__element\d+) in priorities\)\s*\{\s*Probe\.Level each = \(\(Probe\.Level\)\(\(int\)\(\1\)\)\);", Emit(loop));
    }

    [Fact]
    public void ADeconstructionWhoseElementConvertsReadsEachElementOfOneEvaluation()
    {
        var tuple = new TupleType([priority, integer]);
        var deconstruction = new TupleDeconstructionStatement([new LocalVariable("first", level), new LocalVariable("second", integer)],
            Local("pair", tuple), [ToLevel(Local("element", priority)), null]);

        Assert.Matches(@"\(Probe\.Priority, int\) (__tuple\d+) = pair;\s*Probe\.Level first = \(\(Probe\.Level\)\(\(int\)\(\1\.Item1\)\)\);\s*int second = \1\.Item2;", Emit(deconstruction));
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

        Assert.Contains("((Probe.Level)((int)(Probe.Panel.Current())))", writer.ToString(), StringComparison.Ordinal);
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

        Assert.Equal("Probe.Point p = ((Probe.Position)(new Probe.Beacon()));",
            Emit(new LocalDeclarationStatement(new LocalVariable("p", point), conversion)));
    }

    [Fact]
    public void AnOperatorResultEntersTheCarrier()
    {
        var tally = Class("Tally");
        var carrier = new UnionType([integer, text]);
        var conversion = Convert(New(tally), tally, tally, integer, carrier);

        Assert.Contains("((int)(new Probe.Tally()))", Emit(conversion), StringComparison.Ordinal);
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

        Assert.Equal("Probe.Box<long> widened = ((Probe.Box<long>)((long)(5)));",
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
        Assert.Equal("Probe.Sink.Length((pattern).ToString())", Emit(Call(length, [conversion])));
        Assert.Equal("return (pattern).ToString();", Emit(new ReturnStatement(conversion, text)));
    }

    [Fact]
    public void ARegexStepBesideADeclaredOperatorReadsThePatternOnItsSideOfTheCall()
    {
        var label = Class("Label");
        var pattern = Class("Pattern");
        var toLabel = Convert(Local("pattern", regex), label, text, label, label);
        var toRegex = Convert(New(pattern), pattern, pattern, regex, text);

        Assert.Equal("((Probe.Label)((pattern).ToString()))", Emit(toLabel));
        Assert.Equal("(((System.Text.RegularExpressions.Regex)(new Probe.Pattern()))).ToString()", Emit(toRegex));
    }

    [Theory]
    [InlineData("initializer", "int number = ((int)day);")]
    [InlineData("wider", "long number = ((long)day);")]
    [InlineData("optional", "int? number = ((int?)(((int)day)));")]
    [InlineData("assignment", "number = ((int)day)")]
    [InlineData("argument", "Probe.Sink.Take(((int)day))")]
    [InlineData("return", "return ((int)day);")]
    [InlineData("array", "new int[] { ((int)day) }")]
    [InlineData("switch", "=> ((int)day)")]
    [InlineData("fallback", "maybe ?? ((int)day)")]
    [InlineData("tuple", "(((int)day), 1)")]
    [InlineData("index", "panel[((int)day)]")]
    [InlineData("lambda", "=> ((int)day)")]
    [InlineData("operator", "new Probe.Panel() + ((int)day)")]
    public void AClrEnumIsCastWhereItsNumberIsExpected(string site, string expected)
    {
        Assert.Contains(expected, EmitNumberSite(site, Local("day", day)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("initializer", "int number = priority;")]
    [InlineData("assignment", "number = priority")]
    [InlineData("argument", "Probe.Sink.Take(priority)")]
    [InlineData("return", "return priority;")]
    [InlineData("array", "new int[] { priority }")]
    [InlineData("switch", "=> priority")]
    [InlineData("fallback", "maybe ?? priority")]
    [InlineData("tuple", "(priority, 1)")]
    public void AMistEnumEntersItsNumberThroughItsOwnConversion(string site, string expected)
    {
        Assert.Contains(expected, EmitNumberSite(site, Local("priority", priority)), StringComparison.Ordinal);
    }

    [Fact]
    public void AClrEnumEnteringAUnionEntersAsItsNumber()
    {
        var emitted = Emit(new LocalDeclarationStatement(new LocalVariable("either", new UnionType([integer, text])), Local("day", day)));

        Assert.Contains("((int)day)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(nameof(BinaryOperatorKind.Equal), "((int)day) == 2", "2 == ((int)day)")]
    [InlineData(nameof(BinaryOperatorKind.NotEqual), "((int)day) != 2", "2 != ((int)day)")]
    [InlineData(nameof(BinaryOperatorKind.LessThan), "((int)day) < 2", "2 < ((int)day)")]
    [InlineData(nameof(BinaryOperatorKind.LessThanOrEqual), "((int)day) <= 2", "2 <= ((int)day)")]
    [InlineData(nameof(BinaryOperatorKind.GreaterThan), "((int)day) > 2", "2 > ((int)day)")]
    [InlineData(nameof(BinaryOperatorKind.GreaterThanOrEqual), "((int)day) >= 2", "2 >= ((int)day)")]
    [InlineData(nameof(BinaryOperatorKind.Add), "day + 2", "2 + day")]
    [InlineData(nameof(BinaryOperatorKind.Subtract), "day - 2", "2 - day")]
    public void AClrEnumIsCastBesideANumberInAComparisonAndNotInArithmetic(string operation, string left, string right)
    {
        var kind = Enum.Parse<BinaryOperatorKind>(operation);
        var two = HandBuiltModel.Literal(integer, 2);
        var result = kind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract ? integer : built.Type("Boolean");

        Assert.Equal(left, Emit(new BinaryExpression(node, Local("day", day), kind, two, result)));
        Assert.Equal(right, Emit(new BinaryExpression(node, two, kind, Local("day", day), result)));
    }

    [Fact]
    public void AnEnumComparisonThatCSharpAlreadyAcceptsStaysBare()
    {
        var boolean = built.Type("Boolean");

        Assert.Equal("day == other", Emit(new BinaryExpression(node, Local("day", day), BinaryOperatorKind.Equal, Local("other", day), boolean)));
        Assert.Equal("priority == 2", Emit(new BinaryExpression(node, Local("priority", priority), BinaryOperatorKind.Equal, HandBuiltModel.Literal(integer, 2), boolean)));
    }

    [Fact]
    public void ANumberCSharpMayStillHoldAsTheEnumIsCastBesideTheEnum()
    {
        var sum = new BinaryExpression(node, Local("day", day), BinaryOperatorKind.Add, HandBuiltModel.Literal(integer, 1), integer);
        var comparison = new BinaryExpression(node, sum, BinaryOperatorKind.Equal, Local("other", day), built.Type("Boolean"));
        var pattern = new ComparisonPattern(node, integer, ComparisonKind.Equal, Local("other", day));

        Assert.Equal("((int)(day + 1)) == ((int)other)", Emit(comparison));
        Assert.Equal("((int?)(day + 1) == ((int)other))", Emit(new IsPatternExpression(node, sum, pattern, built.Type("Boolean"))));
    }

    [Fact]
    public void AClrEnumStaysAnEnumWhereNoNumberIsExpected()
    {
        var sink = Class("Sink");
        var show = new Method("Show", text, [new Parameter("value", UnknownType.Instance)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = sink,
        };

        Assert.Equal("Probe.Sink.Show(day)", Emit(Call(show, [Local("day", day)])));
        Assert.Equal("Probe.Day same = day;",
            Emit(new LocalDeclarationStatement(new LocalVariable("same", day), Local("day", day))));
    }

    [Theory]
    [InlineData(nameof(ComparisonKind.Equal), "day is (Probe.Day)(2)")]
    [InlineData(nameof(ComparisonKind.GreaterThan), "day is > (Probe.Day)(2)")]
    public void ANumberInAPatternOverAClrEnumIsWrittenAsTheEnum(string comparison, string expected)
    {
        var pattern = new ComparisonPattern(node, day, Enum.Parse<ComparisonKind>(comparison), HandBuiltModel.Literal(integer, 2));

        Assert.Equal(expected, Emit(new IsPatternExpression(node, Local("day", day), pattern, built.Type("Boolean"))));
    }

    [Fact]
    public void AClrEnumMemberInAPatternOverANumberIsComparedAsItsNumber()
    {
        var pattern = new ComparisonPattern(node, integer, ComparisonKind.Equal, Local("day", day));

        Assert.Equal("((int?)number == ((int)day))", Emit(new IsPatternExpression(node, Local("number", integer), pattern, built.Type("Boolean"))));
    }

    [Fact]
    public void AMistEnumMemberHoldingAClrEnumStoresItsNumber()
    {
        var tier = HandBuiltModel.Enum("Tier", integer);
        tier.Assembly = Source;
        tier.MembersList.Add(new EnumMember("Low", isDefault: false, Local("day", day)));
        tier.MembersList.Add(new EnumMember("High", isDefault: false, HandBuiltModel.Literal(integer, 7)));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        EnumEmitter.Emit(tier, writer, diagnostics);

        Assert.Contains("Low = new Tier(((int)day));", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("High = new Tier(7);", writer.ToString(), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private string EmitNumberSite(string site, Expression value)
    {
        var boolean = built.Type("Boolean");
        var maybe = new UnionType([integer, built.Type("Void")]);
        var one = HandBuiltModel.Literal(integer, 1);
        var panel = Class("Panel");
        var take = new Method("Take", integer, [new Parameter("number", integer)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = Class("Sink"),
        };
        var add = new Operator(OperatorKind.Plus, panel, [new Parameter("left", panel), new Parameter("right", integer)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = panel,
        };

        return site switch
        {
            "initializer" => Emit(new LocalDeclarationStatement(new LocalVariable("number", integer), value)),
            "wider" => Emit(new LocalDeclarationStatement(new LocalVariable("number", built.Type("Int64")), value)),
            "optional" => Emit(new LocalDeclarationStatement(new LocalVariable("number", maybe), value)),
            "return" => Emit(new ReturnStatement(value, integer)),
            "assignment" => Emit(new AssignmentExpression(node, Local("number", integer), value, integer)),
            "argument" => Emit(Call(take, [value])),
            "array" => Emit(new ArrayLiteralExpression(node, integer, [value], new ConstructedType(built.Type("Array<,>"), [integer, new UnknownValueType(integer)]))),
            "switch" => Emit(new SwitchExpression(node, Local("flag", boolean), [new SwitchArm(node, new CatchAllPattern(node, boolean, null), null, value)], integer)),
            "fallback" => Emit(new CoalesceExpression(node, Local("maybe", maybe), value, integer)),
            "tuple" => Emit(new TupleLiteralExpression(node, [value, one], [null, null], new TupleType([integer, integer]))),
            "index" => Emit(new IndexExpression(node, Local("panel", panel), value, integer) { ParameterType = integer }),
            "lambda" => Emit(new LambdaExpression(node, [], value, null, false, new FunctionType([], integer))),
            "operator" => Emit(new BinaryExpression(node, New(panel), BinaryOperatorKind.Add, value, panel) { Operator = add, ParameterTypes = [panel, integer] }),
            _ => throw new ArgumentOutOfRangeException(nameof(site)),
        };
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