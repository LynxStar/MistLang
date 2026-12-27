using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class AlternativeValueTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void WideningAnOptionalToUnknownPreservesItsPresence()
    {
        var source = new UnionType([model.Type("Int32"), model.Type("Void")]);

        Assert.Equal(ValueConversion.Upcast, ValueConversions.Direct(source, UnknownType.Instance));
        Assert.Null(ValueConversions.Direct(UnknownType.Instance, source));
    }

    [Fact]
    public void AnUnknownArgumentForgetsOnlyItsOwnSlot()
    {
        var definition = Class("Pair");
        var source = new ConstructedType(definition, [model.Type("Int32"), model.Type("String")]);
        var view = new ConstructedType(definition, [UnknownType.Instance, model.Type("String")]);
        var different = new ConstructedType(definition, [UnknownType.Instance, model.Type("Int32")]);

        Assert.Equal(ValueConversion.Upcast, ValueConversions.Direct(source, view));
        Assert.Null(ValueConversions.Direct(source, different));
        Assert.Null(ValueConversions.Direct(view, source));
    }

    [Fact]
    public void QualifyingThePayloadKeepsTheSelectedConstituent()
    {
        var owner = OwnedClass("Record");
        var borrowed = new QualifiedType(owner, OwnershipKind.Borrowed);
        var union = new UnionType([borrowed, model.Type("Int32")]);

        Assert.Same(borrowed, ValueConversions.Entered(owner, union));
    }

    [Fact]
    public void OnlyAlternativesThatOweAReleaseAreOpenedOnExit()
    {
        var f = new LifetimeFragments();
        var choice = new UnionType([f.Token, f.Int32, f.Shared, f.Void]);

        var ending = Assert.IsType<ValueEnding.Alternatives>(ValueEndings.Action(choice, null));

        Assert.Collection(ending.Payloads, first => Assert.Same(f.Token, first), last => Assert.Same(f.Shared, last));
    }
}

[Trait("Tier", "2")]
public sealed class AlternativeContentTests
{
    private readonly HandBuiltModel model = new();
    private readonly FlowContent content = new(TypeSubstitution.Empty);

    [Fact]
    public void AUnitEnteringAnOptionalResultCaseSelectsAbsence()
    {
        var unit = model.Type("Void");
        var optional = new UnionType([model.Type("Int32"), unit]);
        var result = new ConstructedType(model.Type("Result<,>"), [optional, model.Type("String")]);
        var value = new VoidLiteralExpression(Node(), VoidReading.Singleton, unit);
        var wrap = new ResultConstructionExpression(Node(), value, result, ResultCase.Success);

        var answer = Assert.IsType<ValueAction.Wrap>(content.Of(wrap).Value);

        Assert.True(answer.Absent && answer.Success);
        Assert.Same(optional, answer.Payload);
        Assert.Same(value, answer.Source);
    }

    [Fact]
    public void AbsenceInAWiderUnionNeverOpensTheUnit()
    {
        var unit = model.Type("Void");
        var union = new UnionType([unit, model.Type("Int32"), model.Type("String")]);
        var pattern = new TypeTestPattern(Node(), unit, null, unit) { UnionInput = union };

        var answer = content.Success(pattern, union);

        Assert.Equal(SubjectTest.Absent, answer.Test);
        Assert.Null(answer.Opens);
    }
}