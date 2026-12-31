using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

public sealed class LiteralPredicateDecisionTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Positive", 2.5, null)]
    [InlineData("Positive", 3, null)]
    [InlineData("Positive", 3u, null)]
    [InlineData("Positive", 3ul, null)]
    [InlineData("Positive", 4294967296ul, null)]
    [InlineData("Unit", 0.5, null)]
    [InlineData("Unit", 0.0, null)]
    [InlineData("Unit", 1.0, null)]
    [InlineData("Outside", -2.5, null)]
    [InlineData("NotZero", -2.5, null)]
    [InlineData("FloatUnit", 0.5f, null)]
    [InlineData("DecimalUnit", "half decimal", null)]
    [InlineData("Named", "x", null)]
    [InlineData("Other", "y", null)]
    [InlineData("Escaped", """a\n\"b\\c""", null)]
    [InlineData("Letters", "abc", null)]
    [InlineData("Either", "a", null)]
    [InlineData("Either", "b", null)]
    [InlineData("Digits", "12", null)]
    [InlineData("Quoted", """a\"b""", null)]
    [InlineData("FloatTenth", 0.05f, null)]
    [InlineData("NotLetters", "123", null)]
    [InlineData("LetterOrDigit", "abc", null)]
    [InlineData("LetterOrDigit", "123", null)]
    [InlineData("Positive", -2.5, "MIST0271")]
    [InlineData("Positive", 0u, "MIST0271")]
    [InlineData("Unit", 1.5, "MIST0271")]
    [InlineData("NotZero", -0.0, "MIST0271")]
    [InlineData("FloatUnit", -0.5f, "MIST0271")]
    [InlineData("DecimalUnit", "one and a half decimal", "MIST0271")]
    [InlineData("Tenth", 0.1f, "MIST0271")]
    [InlineData("Named", "anything", "MIST0271")]
    [InlineData("Other", "x", "MIST0271")]
    [InlineData("Escaped", """a\\n\"b\\c""", "MIST0271")]
    [InlineData("Letters", "abc1", "MIST0271")]
    [InlineData("Letters", @"abc\n", "MIST0271")]
    [InlineData("Either", "ab", "MIST0271")]
    [InlineData("Digits", "x12", "MIST0271")]
    [InlineData("FloatTenth", 0.1f, "MIST0271")]
    [InlineData("NotLetters", "abc", "MIST0271")]
    [InlineData("LetterOrDigit", "abc1", "MIST0271")]
    [InlineData("IgnoreCase", "I", "MIST0272")]
    [InlineData("GlobalIgnoreCase", "I", "MIST0272")]
    public void ARefinedLocalJudgesItsLiteralInitializer(string name, object raw, string? expected)
    {
        var h = new HandBuiltRefinements();
        var body = HandBuiltModel.Block(Give(Local(Predicate(h, name)), Value(h, raw)));
        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(expected is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(expected, Assert.Single(findings).Number.Value);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADirectRegexInitializerThatExceedsTheBudgetRemainsUnproven()
    {
        var h = new HandBuiltRefinements();
        var target = h.Regex("(a+)+b", "Slow");
        var body = HandBuiltModel.Block(Give(Local(target), h.Literal(new string('a', 10000))));

        Assert.Equal("MIST0272", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), body)).Number.Value);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Positive", "input")]
    [InlineData("Letters", "inputText")]
    [InlineData("NotLetters", "inputText")]
    [InlineData("LetterOrDigit", "inputText")]
    public void ARefinedLocalRequiresProofFromAnUnrefinedParameter(string predicate, string inputName)
    {
        var h = new HandBuiltRefinements();
        var target = Predicate(h, predicate);
        var parameter = new Parameter(inputName, target.BaseType);
        var input = new LocalVariable(inputName, parameter.Type) { Parameter = parameter };
        var value = Local(target, "value");
        var body = HandBuiltModel.Block(Give(value, Read(input, 40)));

        var finding = Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), body));

        Assert.Equal("MIST0272", finding.Number.Value);
        Assert.Equal(41, finding.Position().Start.Column);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("copy", "Positive", 2.5, null)]
    [InlineData("widening copy", "Unit", 0.5f, null)]
    [InlineData("copy", "Letters", "abc", null)]
    [InlineData("join with same number", "Unit", 0.5, null)]
    [InlineData("join with same apostrophe", "Apostrophe", @"a\'", null)]
    [InlineData("refined copy", "Positive", 2.5, null)]
    [InlineData("refined copy", "Letters", "abc", null)]
    [InlineData("refined return and copy", "Positive", 2.5, null)]
    [InlineData("argument", "Positive", 2.5, null)]
    [InlineData("argument", "Letters", "abc", null)]
    [InlineData("parameter predicate", "Positive", 2.5, null)]
    [InlineData("parameter predicate", "Letters", "abc", null)]
    [InlineData("copy", "NotLetters", "123", null)]
    [InlineData("refined copy", "NotLetters", "123", null)]
    [InlineData("refined return and copy", "NotLetters", "123", null)]
    [InlineData("argument", "LetterOrDigit", "abc", null)]
    [InlineData("argument", "FloatTenth", 0.05f, null)]
    [InlineData("negated refined local", "Positive", 2.5, "MIST0271")]
    [InlineData("widening copy", "Tenth", 0.1f, "MIST0271")]
    [InlineData("reassignment", "Positive", 2.5, "MIST0271")]
    [InlineData("return", "Positive", -2.5, "MIST0271")]
    [InlineData("argument", "Positive", -2.5, "MIST0271")]
    [InlineData("parameter predicate", "Positive", -2.5, "MIST0276")]
    [InlineData("parameter predicate", "Letters", "123", "MIST0276")]
    [InlineData("return", "NotLetters", "abc", "MIST0271")]
    [InlineData("argument", "LetterOrDigit", "abc1", "MIST0271")]
    [InlineData("argument", "FloatTenth", 0.1f, "MIST0271")]
    [InlineData("unknown refined input negated", "Positive", null, "MIST0272")]
    [InlineData("join with different number", "Unit", 0.5, "MIST0272")]
    [InlineData("captured write", "Positive", 2.5, "MIST0272")]
    [InlineData("weak real guard", "Positive", null, "MIST0272")]
    [InlineData("unknown refined input", "Unit", null, "MIST0272")]
    [InlineData("unknown function result", "Positive", null, "MIST0272")]
    public void LiteralProofIsUsedAtTheValueDestination(string form, string name, object? raw, string? expected)
    {
        var h = new HandBuiltRefinements();
        var target = Predicate(h, name, anonymous: form == "parameter predicate");
        var site = HandBuiltModel.Node(40);
        var flag = parameter("flag", h.Bool);
        var input = parameter("input", h.Double);
        var value = raw is null ? input : Value(h, raw, 40);
        var stored = Local(target.BaseType, form == "join with same apostrophe" ? "stored" : "number");
        var copied = Local(target.BaseType, "copy", 40);
        var refined = Local(target, "first", 40);
        var findings = h.Built.Analyze(new RefinementAnalyzer(), body());

        if(expected is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            var finding = Assert.Single(findings);
            Assert.Equal(expected, finding.Number.Value);
            Assert.Equal(41, finding.Position().Start.Column);
        }

        Block body()
        {
            switch(form)
            {
                case "copy":
                case "widening copy":
                    var source = Local(value.Type, "source");
                    return HandBuiltModel.Block(Give(source, value), Give(copied, source), Need(copied, target));
                case "join with same number":
                case "join with different number":
                case "join with same apostrophe":
                    var other = form switch
                    {
                        "join with same number" => h.Literal(0.5),
                        "join with different number" => Value(h, -0.75),
                        _ => h.Literal("a'"),
                    };
                    return HandBuiltModel.Block(Give(stored, value), If(flag, Evaluate(Assign(Read(stored.Local), other))),
                        Need(Read(stored.Local, 40), target));
                case "refined copy":
                    return HandBuiltModel.Block(Give(refined, value), Need(Read(refined.Local, 40), target));
                case "negated refined local":
                    return HandBuiltModel.Block(Give(refined, value), Need(negate(refined), target));
                case "argument":
                case "parameter predicate":
                    var slot = new Parameter("p", target);
                    var inputSlot = new LocalVariable("p", target) { Parameter = slot };
                    var take = new Method("Take", target.BaseType, [slot], default)
                    {
                        Body = HandBuiltModel.Block(new ReturnStatement(Read(inputSlot), target.BaseType)),
                    };
                    var invocation = new InvocationExpression(site, new MethodReferenceExpression(site, take), [value],
                        target.BaseType, take, [target]);
                    return HandBuiltModel.Block(new LocalFunctionStatement(take, [inputSlot]),
                        Give(Local(target.BaseType, "value"), invocation));
                case "return":
                case "refined return and copy":
                case "unknown function result":
                    var returns = form == "unknown function result" ? h.Double : target;
                    var method = new Method(form == "unknown function result" ? "Special" : "Make", returns, [], default)
                    {
                        Body = HandBuiltModel.Block(new ReturnStatement(value, returns)),
                    };
                    var function = new LocalFunctionStatement(method, []);
                    var call = new InvocationExpression(site, new MethodReferenceExpression(site, method), [], returns, method, []);
                    return form switch
                    {
                        "return" => HandBuiltModel.Block(function),
                        "refined return and copy" => HandBuiltModel.Block(function, Need(call, target)),
                        _ => HandBuiltModel.Block(function, Give(stored, call), Need(Read(stored.Local, 40), target)),
                    };
                case "reassignment":
                    return HandBuiltModel.Block(Give(stored, value), Evaluate(Assign(Read(stored.Local), Value(h, -1.0))),
                        Need(Read(stored.Local, 40), target));
                case "captured write":
                    var lambdaType = h.Built.Interner.GetOrCreateFunctionType([], h.Built.Type("Void"));
                    var lambda = new LambdaExpression(site, [], null,
                        HandBuiltModel.Block(Evaluate(Assign(Read(stored.Local), Value(h, -1.0)))), false, lambdaType);
                    var writer = Local(lambdaType, "write");
                    return HandBuiltModel.Block(Give(stored, value), Give(writer, lambda),
                        Evaluate(new InvocationExpression(site, writer, [], h.Built.Type("Void"), null, [])), Need(Read(stored.Local, 40), target));
                case "unknown refined input":
                case "unknown refined input negated":
                    var first = Local(Predicate(h, "Positive"), "first", 40);
                    var argument = new Parameter("first", first.Type);
                    var forwarded = new LocalReferenceExpression(site, new LocalVariable("first", first.Type) { Parameter = argument });
                    var forward = new Method("Forward", h.Built.Type("Void"), [argument], default)
                    {
                        Body = HandBuiltModel.Block(Need(form.EndsWith("negated", StringComparison.Ordinal) ? negate(forwarded) : forwarded, target)),
                    };
                    return HandBuiltModel.Block(new LocalFunctionStatement(forward, [forwarded.Local]));
                default:
                    return HandBuiltModel.Block(If(h.Binary(input, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(0.0)), Need(Read(input.Local, 40), target)));
            }
        }

        LocalReferenceExpression parameter(string name, ProgramModel.Contracts.Types.IMistType type)
        {
            return Read(new LocalVariable(name, type) { Parameter = new Parameter(name, type) });
        }

        UnaryExpression negate(Expression operand)
        {
            return new UnaryExpression(site, UnaryOperatorKind.Negate, operand, target.BaseType);
        }
    }

    private static Expression Value(HandBuiltRefinements h, object raw, int offset = 0)
    {
        var node = HandBuiltModel.Node(offset);
        return raw switch
        {
            double number when BitConverter.DoubleToInt64Bits(number) < 0 => new UnaryExpression(node, UnaryOperatorKind.Negate, h.Literal(-number), h.Double),
            float number when number < 0 => new UnaryExpression(node, UnaryOperatorKind.Negate, h.Literal(-number), h.Built.Type("Single")),
            "half decimal" => h.Literal(0.5m, offset: offset),
            "one and a half decimal" => h.Literal(1.5m, offset: offset),
            uint number => h.Literal(number, h.Built.Type("UInt32"), offset),
            ulong number => h.Literal(number, h.Built.Type("UInt64"), offset),
            _ => h.Literal(raw, offset: offset),
        };
    }

    private static RefinedType Predicate(HandBuiltRefinements h, string name, bool anonymous = false)
    {
        var alias = anonymous ? null : name;
        var text = h.String;
        var real = h.Double;
        return name switch
        {
            "Positive" => h.Refine(real, ComparisonKind.GreaterThan, 0.0, alias),
            "Unit" => h.Between(real, 0.0, 1.0, alias),
            "Outside" => RefinePattern(real, new DisjunctionPattern(HandBuiltModel.Node(), real,
                [h.Compare(real, ComparisonKind.LessThan, 0.0), h.Compare(real, ComparisonKind.GreaterThan, 1.0)]), alias),
            "NotZero" => negated(h.Compare(real, ComparisonKind.Equal, 0.0)),
            "FloatUnit" => h.Between(h.Built.Type("Single"), 0.0f, 1.0f, alias),
            "Tenth" => h.Refine(real, ComparisonKind.LessThanOrEqual, 0.1, alias),
            "FloatTenth" => h.Refine(h.Built.Type("Single"), ComparisonKind.LessThanOrEqual, 0.1, alias),
            "DecimalUnit" => h.Between(h.Built.Type("Decimal"), 0.0m, 1.0m, alias),
            "Named" => h.Refine(text, ComparisonKind.Equal, "x", alias),
            "Other" => negated(h.Compare(text, ComparisonKind.Equal, "x")),
            "Escaped" => h.Refine(text, ComparisonKind.Equal, """a\n\"b\\c""", alias),
            "Apostrophe" => h.Refine(text, ComparisonKind.Equal, "a'", alias),
            "Letters" => h.Regex("[a-z]+", alias),
            "Either" => h.Regex("a|b", alias),
            "Digits" => h.Regex(@"\\d+", alias),
            "Quoted" => h.Regex("""a\"b""", alias),
            "NotLetters" => negated(new RegexPattern(HandBuiltModel.Node(), text, "[a-z]+")),
            "LetterOrDigit" => RefinePattern(text, new DisjunctionPattern(HandBuiltModel.Node(), text,
                [new RegexPattern(HandBuiltModel.Node(), text, "[a-z]+"), new RegexPattern(HandBuiltModel.Node(), text, @"\\d+")]), alias),
            "IgnoreCase" => h.Regex("(?i:i)", alias),
            "GlobalIgnoreCase" => h.Regex("(?i)i", alias),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        RefinedType negated(Pattern pattern)
        {
            return RefinePattern(pattern.NarrowedType, new NegatedPattern(HandBuiltModel.Node(), pattern.NarrowedType, pattern), alias);
        }
    }
}