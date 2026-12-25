using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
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

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class NarrowedConjunctEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly IMistType single;
    private readonly ClassType animal = Class("Animal");
    private readonly ClassType dog;

    public NarrowedConjunctEmissionTests()
    {
        BodyEmitter.ResetTemporaries();
        single = model.Type("Single");
        dog = Class("Dog", animal);
    }

    [Fact]
    public void AMemberTheSubjectLacksIsReadFromTheTypeTheConjunctBeforeItTested()
    {
        var pattern = Both(dog, Test(dog), Weighs(dog));

        Assert.Equal("(o is var __e1 && !((__e1 is Dog and { Weight: var __e2 } && (__e2 > 2.5))))", Text(Not(model.Type("Object"), pattern)));
        Assert.Equal("(o is var __e3 && !((__e3 is Dog and { Weight: var __e4 } && (__e4 > 2.5))))", Text(Not(animal, pattern)));
    }

    [Fact]
    public void AComparisonOnlyTheNarrowedTypeAllowsIsWrittenAgainstIt()
    {
        Assert.Equal("(o is var __e1 && !((__e1 is float and var __e2 && (__e2 > 2.5))))", Text(Not(model.Type("Object"), Both(single, Test(single), Above()))));
    }

    [Fact]
    public void ConjunctsTheSubjectAnswersKeepATestOfTheirOwn()
    {
        Assert.Equal("(o is var __e1 && !(((__e1 is Dog) && (__e1 is { Weight: var __e2 } && (__e2 > 2.5)))))",
            Text(Not(animal, Both(dog, Test(dog), Weighs(animal)))));
        Assert.Equal("(o is var __e3 && !(((__e3 > 2.5) && (__e3 > 2.5))))", Text(Not(single, Both(single, Above(), Above()))));
    }

    [Fact]
    public void AMemberOnlyTheSubjectDeclaresIsReadAfterTheSubjectIsNamedAgainBehindATestForItsAncestor()
    {
        Assert.Equal("o is Animal and Dog and { Age: 3 }", Text(Is(dog, Both(dog, Test(animal), Aged(dog)))));
        Assert.Equal("o is Animal and Dog and { Age: 3 } and { Age: 3 }", Text(Is(dog, Both(dog, Test(animal), Aged(dog), Aged(dog)))));
        Assert.Equal("o is Animal and { Age: 3 }", Text(Is(dog, Both(dog, Test(animal), Aged(animal)))));
        Assert.Equal("o is Dog and { Age: 3 }", Text(Is(animal, Both(dog, Test(dog), Aged(dog)))));
    }

    private IsPatternExpression Is(IMistType subject, Pattern pattern)
    {
        return new IsPatternExpression(Node(), new LocalReferenceExpression(Node(), new LocalVariable("o", subject)), pattern, model.Type("Boolean"));
    }

    private PropertyPattern Aged(ClassType owner)
    {
        var integer = model.Type("Int32");
        var age = new Field("Age", integer, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = owner };
        var three = new ComparisonPattern(Node(), integer, ComparisonKind.Equal, Literal(integer, 3));
        return new PropertyPattern(Node(), dog, [new PropertySubpattern(Node(), age.Name, three, integer, new FieldResult(age, owner, []))]);
    }

    private IsPatternExpression Not(IMistType subject, Pattern pattern)
    {
        return new IsPatternExpression(Node(), new LocalReferenceExpression(Node(), new LocalVariable("o", subject)), new NegatedPattern(Node(), subject, pattern), model.Type("Boolean"));
    }

    private static ConjunctionPattern Both(IMistType narrowed, params Pattern[] operands)
    {
        return new ConjunctionPattern(Node(), narrowed, operands);
    }

    private static TypeTestPattern Test(IMistType tested)
    {
        return new TypeTestPattern(Node(), tested, null);
    }

    private PropertyPattern Weighs(ClassType owner)
    {
        var weight = new Field("Weight", single, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = owner };
        return new PropertyPattern(Node(), dog, [new PropertySubpattern(Node(), weight.Name, Above(), single, new FieldResult(weight, owner, []))]);
    }

    private ComparisonPattern Above()
    {
        return new ComparisonPattern(Node(), single, ComparisonKind.GreaterThan, Literal(model.Type("Double"), 2.5));
    }

    private static string Text(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var text = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return text;
    }
}