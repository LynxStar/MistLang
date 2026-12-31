using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

public sealed class PatternDecisionTests
{
    private readonly HandBuiltRefinements values = new();
    private readonly ClassType animal = Class("Animal");
    private readonly AbstractType shape = new("IShape", "Probe", new Scope(null), null, null);

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Animal", "Dog", "d", null)]
    [InlineData("Dog", "Animal", "a", null)]
    [InlineData("Dog", "Dog", "same", null)]
    [InlineData("IShape", "Dog", "d", null)]
    [InlineData("Dog", "IShape", "sh", null)]
    [InlineData("unknown", "Dog", "d", null)]
    [InlineData("unknown", "Int32", "i", null)]
    [InlineData("Int32", "AdultAge", "age", null)]
    [InlineData("mixed", "String", "s", null)]
    [InlineData("error", "String", "s", null)]
    [InlineData("Int32", "String", "s", "MIST0193")]
    public void ATypeTestIsJudgedAgainstTheHeldType(string held, string named, string binding, string? expected)
    {
        var input = Type(held);
        var tested = held == named ? input : Type(named);
        var pattern = new TypeTestPattern(Node(), tested, new LocalVariable(binding, tested),
            input is UnionType ? tested : null, (tested as RefinedType)?.Predicate);

        Assert.Equal(expected, PatternAnalyzer.TypeFinding(pattern, input, values.Built.Interner)?.Number.Value);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int64", "greater")]
    [InlineData("Int32", "equal")]
    [InlineData("Int64", "equal")]
    [InlineData("mixed", "equal")]
    [InlineData("error bound", "less")]
    public void AComparisonUsesTheHeldTypeAndBound(string held, string relation)
    {
        var input = Type(held);
        Expression bound = held == "error bound" ? new ErrorExpression(Node()) : values.Literal(3);
        var kind = relation == "equal" ? ComparisonKind.Equal : relation == "greater" ? ComparisonKind.GreaterThan : ComparisonKind.LessThan;
        var pattern = new ComparisonPattern(Node(), input, kind, bound);

        Assert.Null(PatternAnalyzer.ComparisonFinding(pattern, input, values.Built.Interner));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnEnumMemberIsAdmittedAsAnEqualityBound()
    {
        var underlying = values.Built.Type("Byte");
        var color = Enum("Color", underlying);
        var red = new EnumMember("Red", false, Literal(underlying, 0L));
        color.MembersList.Add(red);
        var bound = new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), color), red.Name, color,
            member: new EnumMemberResult(red, color));
        var pattern = new ComparisonPattern(Node(), color, ComparisonKind.Equal, bound);

        Assert.Null(PatternAnalyzer.ComparisonFinding(pattern, color, values.Built.Interner)?.Number.Value);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("empty typed properties")]
    [InlineData("typed property binding")]
    [InlineData("string property")]
    [InlineData("ordered property")]
    [InlineData("tuple")]
    [InlineData("anonymous property")]
    [InlineData("conjunction")]
    public void NestedPatternsUseTheInputAtEachPosition(string form)
    {
        var dog = Type("Dog");
        var person = Type("Person");
        var pair = new TupleType([values.Int, values.Int]);
        var anonymous = new AnonymousType(["X"], [values.Int]);
        var input = form switch
        {
            "empty typed properties" => animal,
            "typed property binding" => UnknownType.Instance,
            "tuple" => pair,
            "anonymous property" => anonymous,
            "conjunction" => values.Int,
            _ => person,
        };
        Pattern pattern = form switch
        {
            "empty typed properties" => new PropertyPattern(Node(), dog, [], new LocalVariable("d", dog), new TypeTestPattern(Node(), dog, null)),
            "typed property binding" => new PropertyPattern(Node(), person,
                [PropertyPart((MemberType)person, "Name", values.String, new CatchAllPattern(Node(), values.String, new LocalVariable("name", values.String)))],
                new LocalVariable("person", person), new TypeTestPattern(Node(), person, null)),
            "string property" => new PropertyPattern(Node(), person,
                [PropertyPart((MemberType)person, "Name", values.String, new TypeTestPattern(Node(), values.String, new LocalVariable("name", values.String)))]),
            "ordered property" => new PropertyPattern(Node(), person,
                [PropertyPart((MemberType)person, "Age", values.Int, values.Compare(values.Int, ComparisonKind.GreaterThan, 2))]),
            "tuple" => new TuplePattern(Node(),
                [new TypeTestPattern(Node(), values.Int, new LocalVariable("a", values.Int)), new TypeTestPattern(Node(), values.Int, new LocalVariable("b", values.Int))], pair, null, null),
            "anonymous property" => new PropertyPattern(Node(), anonymous,
                [new PropertySubpattern(Node(), "X", values.Compare(values.Int, ComparisonKind.GreaterThan, 3),
                    values.Int, new FieldResult(anonymous.Fields[0], anonymous, []))]),
            "conjunction" => new ConjunctionPattern(Node(), values.Int,
                [values.Compare(values.Int, ComparisonKind.GreaterThan, 3), values.Compare(values.Int, ComparisonKind.LessThan, 10)]),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
        var test = new IsPatternExpression(Node(), HandBuiltRefinements.Local(input), pattern, values.Bool);

        Assert.Empty(values.Built.Analyze(new PatternAnalyzer(), test));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("siblings", null)]
    [InlineData("broader later", null)]
    [InlineData("distinct constants", null)]
    [InlineData("guarded first", null)]
    [InlineData("union alternatives", null)]
    [InlineData("narrower later", "MIST0199")]
    public void OnlyAPreviousUnguardedCoveringArmMakesAnArmUnreachable(string form, string? expected)
    {
        var input = Type(form == "distinct constants" ? "Int32" : form == "union alternatives" ? "mixed" : "Animal");
        var dog = Type("Dog");
        var cat = Type("Cat");
        var first = form switch
        {
            "narrower later" => new TypeTestPattern(Node(), animal, new LocalVariable("x", animal)),
            "distinct constants" => values.Compare(input, ComparisonKind.Equal, 1),
            "union alternatives" => new TypeTestPattern(Node(), values.Int, new LocalVariable("i", values.Int)),
            _ => (Pattern)new TypeTestPattern(Node(), dog, new LocalVariable("d", dog)),
        };
        var second = form switch
        {
            "siblings" => new TypeTestPattern(Node(), cat, new LocalVariable("c", cat)),
            "broader later" => new TypeTestPattern(Node(), animal, new LocalVariable("x", animal)),
            "distinct constants" => values.Compare(input, ComparisonKind.Equal, 2),
            "union alternatives" => new TypeTestPattern(Node(), values.String, new LocalVariable("s", values.String)),
            _ => (Pattern)new TypeTestPattern(Node(), dog, new LocalVariable(form == "guarded first" ? "e" : "d", dog)),
        };
        var guard = form == "guarded first"
            ? new BinaryExpression(Node(), HandBuiltRefinements.Local(values.Int, "n"), BinaryOperatorKind.GreaterThan, values.Literal(1), values.Bool)
            : null;
        var later = new SwitchArm(Node(20), second, null, values.Literal(2));
        var arms = new List<SwitchArm> { new(Node(), first, guard, values.Literal(1)), later };
        if(form is "siblings" or "distinct constants" or "guarded first")
        {
            arms.Add(new SwitchArm(Node(), new CatchAllPattern(Node(), input, null), null, values.Literal(3)));
        }

        var scrutinee = HandBuiltRefinements.Local(input, form == "distinct constants" ? "n" : form == "union alternatives" ? "mixed" : "animal");
        var expression = new SwitchExpression(Node(), scrutinee, arms, values.Int);
        var diagnostics = values.Built.Analyze(new PatternAnalyzer(), expression);

        if(expected is null)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            var finding = Assert.Single(diagnostics);
            Assert.Equal(expected, finding.Number.Value);
            Assert.Equal(later.Node.Span.Start, Assert.IsType<SourceRange>(finding.Location).Offset);
        }
    }

    private static PropertySubpattern PropertyPart(MemberType owner, string name, IMistType type, Pattern pattern)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = owner };
        return new PropertySubpattern(Node(), name, pattern, type, new FieldResult(field, owner, []));
    }

    private IMistType Type(string name)
    {
        return name switch
        {
            "Animal" => animal,
            "Dog" or "Cat" => Class(name, animal),
            "IShape" => shape,
            "unknown" => UnknownType.Instance,
            "error" => ErrorType.Instance,
            "error bound" => values.Int,
            "AdultAge" => values.Refine(values.Int, ComparisonKind.GreaterThanOrEqual, 18, "AdultAge"),
            "mixed" => values.Built.Interner.GetOrCreateUnionType([values.Int, values.String]),
            _ => values.Built.Type(name),
        };
    }
}