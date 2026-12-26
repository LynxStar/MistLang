using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class OrderedReadEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly IMistType integer;
    private readonly ClassType box = Class("Box");

    public OrderedReadEmissionTests()
    {
        BodyEmitter.ResetTemporaries();
        integer = model.Type("Int32");
    }

    [Fact]
    public void AGetterWrittenAfterAPromotedComparisonIsReadAfterIt()
    {
        var pattern = Tests(box, Part(Ratio(box), Above(2.5)), Part(First(box), Equal(5)));

        Assert.Equal("(b is { Ratio: var __e1 } __e2 && (__e1 > 2.5) && (__e2 is { First: 5 }))", Text(Is(pattern)));
    }

    [Fact]
    public void AGetterWrittenAfterARegexInAnotherOperandIsReadAfterIt()
    {
        var word = new RegexPattern(Node(), model.Type("String"), "z");
        var pattern = new ConjunctionPattern(Node(), box, [Tests(box, Part(Auto("Name", word.NarrowedType), word)), Tests(box, Part(First(box), Equal(5)))]);

        var text = Text(Is(pattern));

        Assert.StartsWith("(b is { Name: var __e1 } and { } __e2 && ", text, StringComparison.Ordinal);
        Assert.EndsWith(" && (__e2 is { First: 5 }))", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AMemberWhoseReadRunsNothingOrComesFirstStaysInThePattern()
    {
        Assert.Equal("(b is { Ratio: var __e1, Count: 5 } && (__e1 > 2.5))",
            Text(Is(Tests(box, Part(Ratio(box), Above(2.5)), Part(Auto("Count", integer), Equal(5))))));
        Assert.Equal("(b is { First: 5, Ratio: var __e2 } && (__e2 > 2.5))",
            Text(Is(Tests(box, Part(First(box), Equal(5)), Part(Ratio(box), Above(2.5))))));
    }

    [Fact]
    public void ARepeatedGetterStaysInOneNativeSwitchWithoutAnOrderingConstraint()
    {
        var first = First(box);

        var text = Text(Switch(Tests(box, Part(first, Equal(2))), Tests(box, Part(first, Equal(1))), Tests(box, Part(first, Equal(3)))));

        Assert.Equal("b switch { { First: 2 } => 1, { First: 1 } => 1, { First: 3 } => 1, var _ => 0 }", text);
    }

    [Fact]
    public void AnUnplannableLaterArmLeavesTheFirstTemporaryForTheNativePattern()
    {
        var slot = new Property("Slot", integer, new MemberModifiers { IsRef = true }) { DeclaringType = box };
        var ordered = Tests(box, Part(Ratio(box), Above(2.5)), Part(First(box), Equal(5)));

        var text = Text(Switch(ordered, Tests(box, Part(slot, Equal(4)))));

        Assert.StartsWith("b switch { { Ratio: var __e1,", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheArmsOfASwitchReadTheGetterOnceAndAfterTheTestBeforeIt()
    {
        var first = First(box);

        var text = Text(Switch(Tests(box, Part(Ratio(box), Above(2.5)), Part(first, Equal(5))), Tests(box, Part(first, Equal(4)))));

        var read = text.IndexOf("__e5 = __e1.First)", StringComparison.Ordinal);
        Assert.StartsWith("(b is var __e1 && ", text, StringComparison.Ordinal);
        Assert.InRange(text.IndexOf(" > 2.5)", StringComparison.Ordinal), 0, read);
        Assert.Equal(2, text.Split("(__e4 || ((__e5 = __e1.First) is var _ && (__e4 = true)))").Length - 1);
    }

    [Fact]
    public void AnArmThatAloneReadsMembersTestsTheGetterInItsGuard()
    {
        var text = Text(Switch(Tests(box, Part(Ratio(box), Above(2.5)), Part(First(box), Equal(5)))));

        Assert.Equal("b switch { { Ratio: var __e1 } __e2 when (__e1 > 2.5) && (__e2 is { First: 5 }) => 1, var _ => 0 }", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructWhoseGetterWritesItIsTestedMemberByMemberInPlace(bool throughACall)
    {
        var structure = Struct("Count");
        var hits = new Field("Hits", integer, default, new MemberModifiers()) { DeclaringType = structure };
        var write = new ExpressionStatement(new AssignmentExpression(
            Node(), new MemberAccessExpression(Node(), new ThisExpression(Node(), structure), hits.Name, integer, member: new FieldResult(hits, structure, [])), Literal(integer, 1), integer));
        var up = new Method("Up", integer, [], new MemberModifiers()) { DeclaringType = structure, Body = Block(write, new ReturnStatement(Literal(integer, 1), integer)) };
        var call = new ReturnStatement(new InvocationExpression(Node(), new MethodReferenceExpression(Node(), up), [], integer, up, []), integer);
        var next = Getter("Next", structure, throughACall ? Block(call) : up.Body);

        var text = Text(Is(Tests(structure, Part(Ratio(structure), Above(1.0)), Part(next, Equal(1)))));

        Assert.Equal("((b.Ratio is var __e1 && (__e1 > 1.0)) && (b.Next is 1))", text);
    }

    private IsPatternExpression Is(Pattern pattern)
    {
        return new IsPatternExpression(Node(), Read(pattern.NarrowedType), pattern, model.Type("Boolean"));
    }

    private SwitchExpression Switch(params Pattern[] patterns)
    {
        var arms = patterns.Select(pattern => new SwitchArm(Node(), pattern, null, Literal(integer, 1)));
        return new SwitchExpression(Node(), Read(box), [.. arms, new SwitchArm(Node(), new CatchAllPattern(Node(), box, null), null, Literal(integer, 0))], integer);
    }

    private static LocalReferenceExpression Read(IMistType type)
    {
        return new LocalReferenceExpression(Node(), new LocalVariable("b", type));
    }

    private static PropertyPattern Tests(IMistType type, params PropertySubpattern[] members)
    {
        return new PropertyPattern(Node(), type, [.. members], null, null);
    }

    private static PropertySubpattern Part(Property property, Pattern pattern)
    {
        return new PropertySubpattern(Node(), property.Name, pattern, property.Type, new PropertyResult(property, property.DeclaringType!, []));
    }

    private ComparisonPattern Above(double bound)
    {
        return new ComparisonPattern(Node(), model.Type("Single"), ComparisonKind.GreaterThan, Literal(model.Type("Double"), bound));
    }

    private ComparisonPattern Equal(int value)
    {
        return new ComparisonPattern(Node(), integer, ComparisonKind.Equal, Literal(integer, value));
    }

    private Property Ratio(MemberType owner)
    {
        return new Property("Ratio", model.Type("Single"), new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } };
    }

    private Property Auto(string name, IMistType type)
    {
        return new Property(name, type, new MemberModifiers()) { DeclaringType = box, Getter = new PropertyAccessor { IsAuto = true } };
    }

    private Property First(MemberType owner)
    {
        return Getter("First", owner, Block(new ReturnStatement(Literal(integer, 5), integer)));
    }

    private Property Getter(string name, MemberType owner, Block body)
    {
        return new Property(name, integer, new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor { Body = body } };
    }

    private static string Text(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var text = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return text;
    }
}