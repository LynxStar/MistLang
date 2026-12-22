using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Decisions of the Origins survey that a consumer reads and no other test pinned. <see cref="Origins.Shares"/> is what
/// <c>ThisEscapes</c> asks before it trusts a pure member unread: a result that can hold a changeable object can hand
/// <c>this</c> back, so a struct is judged by the instance fields a copy of it carries and a tuple by its elements
/// (purity Requirement 6.1, a scope owns what it creates). A <c>with</c> binding names the value the block made
/// ambient, so a binding over a construction is the scope's own and a binding over an input is not. A compound
/// assignment stores its operator's result in the local, which the scope did not create, so a reference local it
/// rewrites is no longer the construction it was declared over. A pattern binding names the scrutinee it matched, so
/// it holds what the scrutinee is wherever in the match it binds: under a plain type test, as one operand of an
/// <c>and</c>, or in a switch expression's arm.
/// </summary>
public sealed class OriginSurveyDecisionTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType widget = HandBuiltModel.Class("Widget");
    private readonly ClassType text;
    private readonly ClassType boolean;

    public OriginSurveyDecisionTests()
    {
        text = model.Type("String");
        boolean = model.Type("Boolean");
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a struct holding a changeable reference", true)]
    [InlineData("a struct holding a changeable reference only in a static field", false)]
    [InlineData("a struct holding only a string", false)]
    [InlineData("a struct holding a struct that holds a changeable reference", true)]
    [InlineData("a tuple with one changeable element", true)]
    [InlineData("a tuple of strings", false)]
    public void AValueSharesStateOnlyThroughTheInstanceFieldsAndElementsACopyCarries(string shape, bool shares)
    {
        IMistType type = shape switch
        {
            "a struct holding a changeable reference" => Holding("Holder", widget),
            "a struct holding a changeable reference only in a static field" => Holding("Registry", widget, isStatic: true),
            "a struct holding only a string" => Holding("Label", text),
            "a struct holding a struct that holds a changeable reference" => Holding("Outer", Holding("Inner", widget)),
            "a tuple with one changeable element" => new TupleType([text, widget]),
            "a tuple of strings" => new TupleType([text, text]),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
        };

        Assert.Equal(shares, Origins.Shares(type));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("made", "Own")]
    [InlineData("given", "External")]
    public void AWithBindingHoldsWhatItsValueIs(string value, string expected)
    {
        var given = new LocalVariable("given", widget) { Parameter = new Parameter("given", widget) };
        Expression ambient = value == "made"
            ? new NewExpression(HandBuiltModel.Node(), widget, [], null, [], [])
            : Read(given);
        var binding = new LocalVariable("current", widget);
        var scope = new WithBlockStatement(ambient, HandBuiltModel.Block(), binding);
        var origins = new Origins(HandBuiltModel.Block(scope), null, ScopeKind.Pure, keepsReceiver: member => ReferenceEquals(member, widget));

        Assert.Equal(Enum.Parse<Origin>(expected), origins.Of(Read(binding)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "Own")]
    [InlineData(true, "External")]
    public void ACompoundAssignmentRewritesAConstructedLocalWithItsOperatorsResult(bool rewritten, string expected)
    {
        var made = new LocalVariable("made", widget);
        var given = new LocalVariable("given", widget) { Parameter = new Parameter("given", widget) };
        var plus = new Operator(OperatorKind.Plus, widget, [new Parameter("left", widget), new Parameter("right", widget)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = widget,
        };
        List<Statement> statements = [new LocalDeclarationStatement(made, new NewExpression(HandBuiltModel.Node(), widget, [], null, [], []))];
        if(rewritten)
        {
            statements.Add(new ExpressionStatement(new CompoundAssignmentExpression(
                HandBuiltModel.Node(), Read(made), BinaryOperatorKind.Add, Read(given), widget, plus, IncrementForm.None)));
        }

        var origins = new Origins(HandBuiltModel.Block([.. statements]), null, ScopeKind.Pure, keepsReceiver: member => ReferenceEquals(member, widget));

        Assert.Equal(Enum.Parse<Origin>(expected), origins.Of(Read(made)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a type test", "made", "Own")]
    [InlineData("a type test", "given", "External")]
    [InlineData("the second operand of a conjunction", "made", "Own")]
    [InlineData("the second operand of a conjunction", "given", "External")]
    [InlineData("a switch expression arm", "made", "Own")]
    [InlineData("a switch expression arm", "given", "External")]
    [InlineData("no pattern", "made", "External")]
    public void APatternBindingHoldsWhatItsScrutineeIs_WhereverInTheMatchItBinds(string position, string scrutinee, string expected)
    {
        var made = new LocalVariable("made", widget);
        var given = new LocalVariable("given", widget) { Parameter = new Parameter("given", widget) };
        var source = Read(scrutinee == "made" ? made : given);
        var bound = new LocalVariable("bound", widget);
        Expression match = position switch
        {
            "a type test" => new IsPatternExpression(HandBuiltModel.Node(), source, new TypeTestPattern(HandBuiltModel.Node(), widget, bound), boolean),
            "the second operand of a conjunction" => new IsPatternExpression(HandBuiltModel.Node(), source, new ConjunctionPattern(HandBuiltModel.Node(), widget,
                [new TypeTestPattern(HandBuiltModel.Node(), widget, null), new CatchAllPattern(HandBuiltModel.Node(), widget, bound)]), boolean),
            "a switch expression arm" => new SwitchExpression(HandBuiltModel.Node(), source,
                [
                    new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), widget, bound), null, HandBuiltModel.Literal(boolean, true)),
                    new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), widget, null), null, HandBuiltModel.Literal(boolean, false)),
                ], boolean),
            "no pattern" => new IsPatternExpression(HandBuiltModel.Node(), source,
                new TypeTestPattern(HandBuiltModel.Node(), widget, new LocalVariable("other", widget)), boolean),
            _ => throw new ArgumentOutOfRangeException(nameof(position), position, null),
        };
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(made, new NewExpression(HandBuiltModel.Node(), widget, [], null, [], [])),
            new ExpressionStatement(match));

        Assert.Equal(Enum.Parse<Origin>(expected), new Origins(body, null, ScopeKind.Pure, keepsReceiver: member => ReferenceEquals(member, widget)).Of(Read(bound)));
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    private static StructType Holding(string name, IMistType held, bool isStatic = false)
    {
        var holder = HandBuiltModel.Struct(name);
        holder.FieldsList.Add(new Field("Held", held, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = holder });
        return holder;
    }
}