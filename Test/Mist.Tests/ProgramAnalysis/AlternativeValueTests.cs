using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
    public void WideningAnOptionalOpensOnlyThePresentPathAndRequiresAnAbsentDestination()
    {
        var number = model.Type("Int32");
        var wide = model.Type("Int64");
        var unit = model.Type("Void");
        var source = new UnionType([number, unit]);

        Assert.Same(number, ValueConversions.PresentSource(source, new UnionType([wide, unit])));
        Assert.Null(ValueConversions.PresentSource(source, new UnionType([wide, model.Type("String")])));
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

        Assert.Same(borrowed, ValueConversions.Entered(new UnionConversion(owner, union, [])));
    }

    [Fact]
    public void EqualDelegateShapesWithDifferentPurityRequireTheEntryTag()
    {
        var pure = new FunctionType([], model.Type("Int32"), true);
        var impure = new FunctionType([], model.Type("Int32"));
        var text = model.Type("String");
        var union = new UnionType([pure, impure, text]);

        Assert.True(Assert.Single(ValueConversions.Probes(union, pure)).Entry);
        Assert.False(Assert.Single(ValueConversions.Probes(union, text)).Entry);
    }

    [Fact]
    public void ACallableProbeRetainsItsWrittenResultEvenWhenTheUnionStoresOneShape()
    {
        var number = model.Type("Int32");
        var cell = Class("Cell");
        var shared = new FunctionType([], new ConstructedType(cell, [new UnknownValueType(number)]));
        var written = new FunctionType([], new ConstructedType(cell, [new LiftedType(number, 7L)]));
        var union = new UnionType([shared, model.Type("String")]);

        var probe = Assert.Single(ValueConversions.Probes(union, written));

        Assert.True(probe.Entry);
        Assert.Same(written, probe.Type);
    }

    [Fact]
    public void AnArrayProbeKeepsTheRequiredLengthAfterErasure()
    {
        var number = model.Type("Int32");
        var sized = new ConstructedType(model.Type("Array<,>"), [number, new LiftedType(number, 3L)]);
        var target = new UnionType([sized, model.Type("Void")]);

        Assert.Collection(ValueConversions.Probes(UnknownType.Instance, target),
            probe => Assert.Equal(3, probe.Length),
            probe => Assert.True(probe.Absent));
    }

    [Fact]
    public void TupleProbesKeepEachLengthAtItsOwnPosition()
    {
        var number = model.Type("Int32");
        var sized = new ConstructedType(model.Type("Array<,>"), [number, new LiftedType(number, 3L)]);
        var target = new TupleType([sized, new TupleType([number, sized])]);

        var probe = Assert.Single(ValueConversions.Probes(UnknownType.Instance, target));

        Assert.Collection(probe.Lengths, first => Assert.Equal([0], first.Path), last => Assert.Equal([1, 1], last.Path));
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
    private readonly FlowContent content = new(CloneDerivation.Empty, TypeSubstitution.Empty);

    [Fact]
    public void AProvenCorrelationProjectsOnlyTheSelectedPayload()
    {
        var number = model.Type("Int32");
        var text = model.Type("String");
        var chosen = new TupleType([number, text]);
        var union = new UnionType([new TupleType([number, number]), chosen]);
        var any = new CatchAllPattern(Node(), UnknownType.Instance, null);
        var pattern = new TuplePattern(Node(), [any, any], chosen, null, null) { CorrelatedInput = union, Constituent = chosen };

        Assert.True(TypeIdentity.Same(chosen, Assert.Single(content.Tuple(pattern, union).Alternatives)));
    }

    [Fact]
    public void CorrelationPreservesWholeAlternativesOfTheRequestedWidth()
    {
        var number = model.Type("Int32");
        var text = model.Type("String");
        var first = new TupleType([number, text]);
        var last = new TupleType([text, number]);
        var union = new UnionType([first, new TupleType([text, text, text]), last]);
        var any = new CatchAllPattern(Node(), UnknownType.Instance, null);
        var pattern = new TuplePattern(Node(), [any, any], union, null, null) { CorrelatedInput = union };

        Assert.Collection(content.Tuple(pattern, union).Alternatives,
            left => Assert.True(TypeIdentity.Same(first, left)),
            right => Assert.True(TypeIdentity.Same(last, right)));
    }

    [Fact]
    public void AReleaseCanRecurThroughOneOfSeveralResultAlternatives()
    {
        var f = new LifetimeFragments();
        var alternatives = new UnionType([f.Int32, f.Token, f.Void]);
        var result = new ConstructedType(model.Type("Result<,>"), [alternatives, model.Type("String")]);
        f.Token.MethodsList.Clear();
        f.Token.MethodsList.Add(new Method("Drop", result, [], default) { DeclaringType = f.Token });

        Assert.True(Assert.IsType<ValueEnding.Call>(ValueEndings.Action(f.Token, null)).Recursive);
    }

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