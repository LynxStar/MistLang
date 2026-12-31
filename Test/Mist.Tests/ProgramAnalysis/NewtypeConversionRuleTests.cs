using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

public sealed class NewtypeConversionRuleTests
{
    private readonly NewtypeConversionFragments f = new();

    [Trait("Tier", "1")]
    [Theory]
    [InlineData("Position", "Point", null)]
    [InlineData("Cash", "Money", null)]
    [InlineData("Position", "unknown", null)]
    [InlineData("IntPair", "Pair<int,string>", null)]
    [InlineData("Kept<int>", "Held<int>", null)]
    [InlineData("Swapped<int,string>", "Pair<string,int>", null)]
    [InlineData("Kept<int>", "Wrapper", null)]
    [InlineData("(Kept<int>,int)", "(Held<int>,int)", null)]
    [InlineData("Point", "Position", "MIST0158")]
    [InlineData("Position", "Coord", "MIST0158")]
    [InlineData("Actor", "Entity", "MIST0158")]
    [InlineData("IntPair", "Pair<string,int>", "MIST0157")]
    [InlineData("Kept<int>", "Held<string>", "MIST0157")]
    [InlineData("Swapped<int,string>", "Pair<int,string>", "MIST0157")]
    [InlineData("Held<int>", "Kept<int>", "MIST0158")]
    [InlineData("Kept<int>|Entity", "Held<int>|Entity", "MIST0157")]
    public void ACopyIsImplicitOnlyInItsPermittedDirection(string from, string to, string? diagnostic)
    {
        Assert.Equal(diagnostic, Assignability.Judge(f[from], f[to], f.Interner)?.Number.Value);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADeclaredImplicitConversionCanBeFollowedByAnImplicitCopy()
    {
        var gauge = Assert.IsType<ClassType>(f["Gauge"]);
        var position = f["Position"];
        var point = f["Point"];
        var constructor = new Constructor("Gauge", gauge, [], DeclarationFragments.Public) { DeclaringType = gauge };
        var operand = new NewExpression(Node(20), gauge, [], constructor, [], []);
        var converted = new ImplicitConversionExpression(operand.Node, operand, position,
            [new ConversionFunction(Assert.Single(gauge.CastOperatorsList), gauge, position)]);
        var declaration = new LocalDeclarationStatement(new LocalVariable("leavesFreeAfterADeclaredImplicit", point), converted);

        Assert.Empty(f.Built.Analyze(new AssignabilityAnalyzer(), declaration));
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData("Point", "Position", "Point", null)]
    [InlineData("Money", "Cash", "Money", null)]
    [InlineData("Position", "Coord", "Point", null)]
    [InlineData("Pair<int,string>", "IntPair", "Pair<int,string>", null)]
    [InlineData("Held<int>", "Kept<int>", "Held<int>", null)]
    [InlineData("Held<string>", "Kept<string>", "Held<string>", null)]
    [InlineData("Pair<string,int>", "Swapped<int,string>", "Pair<string,int>", null)]
    [InlineData("Held<string>", "Kept<int>", "Held<int>", "MIST0151")]
    [InlineData("Tagged<int,string>", "Packed<int,string>", null, "MIST0149")]
    public void ACastJudgesTheOperandAgainstTheSelectedClosedParameter(string from, string to, string? parameter, string? diagnostic)
    {
        var target = f[to];
        IReadOnlyList<ConversionFunction> selected = parameter is null ? [] : [NewtypeConversionFragments.CopyInto(target, f[parameter])];
        var cast = new CastExpression(Node(30), CastOperand(from), target, selected, target);

        Assert.Equal(diagnostic, CastAnalyzer.Judge(cast, f.Interner, CloneConversionRefusals.None)?.Number.Value);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ACopyAcceptsTheResultOfTheSelectedImplicitConversion()
    {
        var reading = Assert.IsType<ClassType>(f["Reading"]);
        var point = f["Point"];
        var position = f["Position"];
        var operand = new LocalReferenceExpression(Node(20), new LocalVariable("reading", reading));
        var conversion = new ImplicitConversionExpression(operand.Node, operand, point,
            [new ConversionFunction(Assert.Single(reading.CastOperatorsList), reading, point)]);
        var copy = NewtypeConversionFragments.CopyInto(position, point);
        var cast = new CastExpression(Node(30), conversion, position, [copy], position);

        Assert.Null(CastAnalyzer.Judge(cast, f.Interner, CloneConversionRefusals.None));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASelectedCopyThatCannotTakeTheOperandReportsTheCastArgumentMismatch()
    {
        var target = f["Kept<int>"];
        var from = CastOperand("Held<string>");
        var selected = NewtypeConversionFragments.CopyInto(target, f["Held<int>"]);
        var cast = new CastExpression(Node(30), from, target, [selected], target);

        var diagnostic = Assert.Single(f.Built.Analyze(new CastAnalyzer(), cast));

        Assert.Equal("MIST0151", diagnostic.Number.Value);
        Assert.Equal(30, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Trait("Tier", "2")]
    [Theory]
    [InlineData("Node<int>", "Chain<int>", "'Node<int> | void' in the source is a 'Chain<int> | void'")]
    [InlineData("Node<int>", "IntChain", "'Node<int> | void' in the source is a 'IntChain | void'")]
    [InlineData("Chain<int>", "Node<int>", "'Node<int> | void' in the source is a 'Chain<int> | void'")]
    public void ACopyThatDoesNotHold_NamesTheFieldAndSaysWhatWouldSayHowToCopyIt(string from, string to, string slots)
    {
        var value = CastOperand(from);
        var target = f[to];
        var toNewtype = from == "Node<int>";
        var findings = toNewtype
            ? f.Built.Analyze(new CastAnalyzer(), new CastExpression(value.Node, value, target, [], target))
            : f.Built.Analyze(new AssignabilityAnalyzer(), new LocalDeclarationStatement(
                new LocalVariable("dest", target), value));

        var refusal = Assert.Single(findings);
        Assert.Equal("MIST0153", refusal.Number.Value);
        Assert.Equal(30, Assert.IsType<SourceRange>(refusal.Location).Offset);
        Assert.Contains("does not hold at 'Next'", refusal.Message);
        Assert.Contains(slots, refusal.Message);
        Assert.Contains("implements no 'IClonable<Node<int>>'", refusal.Message);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ACastBetweenAMutableClassAndItsNewtype_CopiesThroughTheDerivedClone(bool generic, bool toSource)
    {
        var integer = new StructType("Int32", "Standard", null, null, null)
        {
            Modifiers = DeclarationFragments.Public with { IsReadonly = true, IsIntrinsic = true, IsOwned = true },
        };
        var entity = f.Entity;
        var actor = Assert.IsType<ClassType>(f["Actor"]);
        entity.FieldsList.Add(new Field("Id", integer, default, DeclarationFragments.Public) { DeclaringType = entity });
        actor.FieldsList.Add(new Field("Id", integer, default, DeclarationFragments.Public) { DeclaringType = actor });
        var crate = f.Interner.GetOrCreateConstructedType(f.Crate, [integer]);
        var crated = f.Interner.GetOrCreateConstructedType(f.Crated, [integer]);
        f.Built.Model.Clones = new CloneDerivation([entity, actor, f.Crate, f.Crated]);
        IMistType source = generic ? crate : entity;
        IMistType clone = generic ? crated : actor;
        var (from, to) = toSource ? (clone, source) : (source, clone);

        Expression operand;
        if(generic)
        {
            var definition = toSource ? f.Crated : f.Crate;
            var constructor = new Constructor(definition.Name, definition,
                [new Parameter("item", definition.TypeParametersList[0])], DeclarationFragments.Public)
            {
                DeclaringType = definition,
            };
            operand = new NewExpression(Node(20), from, [Literal(integer, 1)], constructor, [], [integer]);
        }
        else
        {
            operand = new LocalReferenceExpression(Node(20), new LocalVariable(toSource ? "actor" : "entity", from));
        }

        var copy = generic ? f.DerivedCopy(from, to)
            : new ConversionFunction(actor.CastOperatorsList[toSource ? 0 : 1], from, to);
        var cast = new CastExpression(Node(30), operand, to, [copy], to);
        var statement = new LocalDeclarationStatement(new LocalVariable("copied", to), cast);

        Assert.Empty(f.Built.Analyze(new CastAnalyzer(), cast));
        Assert.Empty(f.Built.Analyze(new OperatorAnalyzer(), cast));
        Assert.Empty(f.Built.Analyze(new AssignabilityAnalyzer(), statement));
    }

    [Trait("Tier", "2")]
    [Theory]
    [InlineData("Crate<Entity>", "Crated<Entity>")]
    [InlineData("Crated<Entity>", "Crate<Entity>")]
    public void ADerivedCopyCannotUseAnInstantiationThatCannotBeCloned(string from, string to)
    {
        f.Built.Model.Clones = new CloneDerivation([f.Entity, f.Crate, f.Crated]);
        var cast = new CastExpression(Node(30), CastOperand(from), f[to], [f.DerivedCopy(f[from], f[to])], f[to]);

        var diagnostic = Assert.Single(f.Built.Analyze(new OperatorAnalyzer(), cast));

        Assert.Equal("MIST0506", diagnostic.Number.Value);
        Assert.Equal(30, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData("Position", "Point", "MIST0193")]
    [InlineData("Cash", "Money", "MIST0193")]
    [InlineData("Money", "Cash", "MIST0193")]
    [InlineData("Position?", "Point", "MIST0193")]
    [InlineData("Kept<int>", "Held<int>", "MIST0193")]
    [InlineData("unknown", "Position", null)]
    [InlineData("unknown", "Point", null)]
    [InlineData("int", "long", null)]
    public void ATypePatternDistinguishesACopyFromTheTypeItself(
        string from, string to, string? diagnostic)
    {
        var tested = f[to];
        var pattern = new TypeTestPattern(Node(30), tested, null);

        Assert.Equal(diagnostic, PatternAnalyzer.TypeFinding(pattern, f[from], f.Interner, asksOnly: true)?.Number.Value);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("negation")]
    [InlineData("arm")]
    public void ACopyDoesNotBecomeATypeTestUnderANegationOrInAnArm(string position)
    {
        var source = f["Point"];
        var held = new LocalReferenceExpression(Node(), new LocalVariable("position", f["Position"]));
        var typeTest = new TypeTestPattern(Node(30), source, position == "arm" ? new LocalVariable("p", source) : null);
        Expression expression = position == "negation"
            ? new IsPatternExpression(Node(), held, new NegatedPattern(Node(), held.Type, typeTest), f.Built.Type("Boolean"))
            : new SwitchExpression(Node(), held,
                [new SwitchArm(Node(20), typeTest, null, Literal(f["int"], 1)),
                    new SwitchArm(Node(40), new CatchAllPattern(Node(40), held.Type, null), null, Literal(f["int"], 0))],
                f["int"]);

        var diagnostic = Assert.Single(f.Built.Analyze(new PatternAnalyzer(), expression));

        Assert.Equal("MIST0193", diagnostic.Number.Value);
        Assert.Equal(30, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    private Expression CastOperand(string written)
    {
        var type = f[written];
        var integer = f["int"];
        var text = f.Built.Type("String");
        IReadOnlyList<Expression>? arguments = written switch
        {
            "Held<int>" => [Literal(integer, 4)],
            "Held<string>" => [Literal(text, "s")],
            "Pair<string,int>" => [Literal(text, "d"), Literal(integer, 4)],
            "Tagged<int,string>" or "Node<int>" or "Chain<int>" => [Literal(integer, 1)],
            "Crate<Entity>" or "Crated<Entity>" => [new LocalReferenceExpression(Node(20), new LocalVariable("entity", f.Entity))],
            _ => null,
        };
        if(arguments is null)
        {
            var name = written switch
            {
                "Point" => "point",
                "Money" => "money",
                "Position" => "position",
                "Pair<int,string>" => "pair",
                _ => throw new ArgumentOutOfRangeException(nameof(written)),
            };
            return new LocalReferenceExpression(Node(20), new LocalVariable(name, type));
        }

        var definition = Assert.IsAssignableFrom<ConcreteType>(Assert.IsType<ConstructedType>(type).Definition);
        var parameters = arguments.Select(argument => argument.Type).ToList();
        var constructor = new Constructor(definition.Name, definition,
            definition.TypeParametersList.Take(arguments.Count).Select((slot, index) => new Parameter($"arg{index}", slot)).ToList(),
            DeclarationFragments.Public)
        {
            DeclaringType = definition,
        };
        return new NewExpression(Node(30), type, arguments, constructor, [], parameters);
    }
}