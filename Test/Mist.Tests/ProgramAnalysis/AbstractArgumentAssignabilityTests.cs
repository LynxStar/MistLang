using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class AbstractArgumentAssignabilityTests
{
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public void ARefAnswerCannotBridgeFromANominalSlotToAnErasedView(bool closesParameter, bool returnsRef, bool refused)
    {
        var box = HandBuiltModel.Class("Box<>");
        var element = new TypeParameter("A", 0, new Scope(null), null);
        var view = new ConstructedType(box, [UnknownType.Instance]);
        var declared = closesParameter ? new ConstructedType(box, [element]) : view;
        var target = TypeSubstitution.Empty.With(element, UnknownType.Instance);
        var slot = member(declared);
        var answer = member(view);

        Assert.Equal(refused, ConformanceAnalyzer.RefSignatureMismatch(slot, answer, target, TypeSubstitution.Empty, interner: null) is not null);

        Method member(IMistType type)
        {
            return returnsRef
                ? new Method("Get", type, [], new MemberModifiers { IsRef = true })
                : new Method("Read", UnknownType.Instance, [new Parameter("x", type, new ParameterModifier(false, true, OwnershipKind.Unrestricted))], default);
        }
    }

    [Theory]
    [InlineData(false, false, true, "MIST0157")]
    [InlineData(false, true, true, "MIST0157")]
    [InlineData(false, false, false, null)]
    [InlineData(true, false, true, null)]
    [InlineData(true, true, true, null)]
    public void OnlyAWideningIntoANominalParameterIsRefused(bool exact, bool derived, bool closesParameter, string? expected)
    {
        var element = new TypeParameter("A", 0, new Scope(null), null);
        var box = HandBuiltModel.Class("Box<>");
        var closed = new ConstructedType(box, [UnknownType.Instance]);
        var declared = closesParameter ? new ConstructedType(box, [element]) : closed;
        var from = exact ? closed : new ConstructedType(box, [new HandBuiltModel().Type("Int32")]);
        var derivedType = HandBuiltModel.Class("Derived");
        derivedType.BaseType = from;

        Assert.Equal(expected, Assignability.JudgeAbstractArgument(derived ? derivedType : from, closed, declared)?.Number.Value);
    }

    [Theory]
    [InlineData(false, true, false, false, "MIST0157")]
    [InlineData(false, true, true, false, "MIST0157")]
    [InlineData(false, true, false, true, "MIST0157")]
    [InlineData(true, true, false, false, null)]
    [InlineData(false, false, false, false, null)]
    public void TupleElementsUseTheNominalConversionRequiredByTheSlot(bool exact, bool closesParameter, bool nested, bool optional, string? expected)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var parameter = new TypeParameter("A", 0, new Scope(null), null);
        var box = HandBuiltModel.Class("Box<>");
        var declared = tupleOf(closesParameter ? parameter : UnknownType.Instance);
        var target = tupleOf(UnknownType.Instance);
        var source = tupleOf(exact ? UnknownType.Instance : integer);

        Assert.Equal(expected, Assignability.JudgeAbstractArgument(
            source,
            optional ? new UnionType([target, built.Type("Void")]) : target,
            optional ? new UnionType([declared, built.Type("Void")]) : declared)?.Number.Value);

        TupleType tupleOf(IMistType argument)
        {
            var tuple = new TupleType([new ConstructedType(box, [argument]), integer]);
            return nested ? new TupleType([integer, tuple]) : tuple;
        }
    }

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public void ACompositeAnswerMustKeepTheSlotElementConstruction(bool tuple, bool constructedElement, bool slotClosesElement, bool mismatch)
    {
        var built = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<>");
        var parameter = new TypeParameter("A", 0, new Scope(null), null);
        var declared = composite(slotClosesElement ? parameter : UnknownType.Instance);
        var supplied = composite(UnknownType.Instance);
        var closing = TypeSubstitution.Empty.With(parameter, UnknownType.Instance);

        Assert.Equal(mismatch, AbstractSlotViews.SignatureMismatch(declared, supplied, closing, interner: null) is not null);

        IMistType composite(IMistType argument)
        {
            var element = constructedElement ? new ConstructedType(box, [argument]) : argument;
            return tuple
                ? new TupleType([element, UnknownType.Instance])
                : new ConstructedType(built.Type("Array<,>"), [element, UnknownType.Instance]);
        }
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    public void AFunctionAnswerMustKeepTheSlotParameterAndResultConstructions(bool inResult, bool closesParameter, bool mismatch)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var box = HandBuiltModel.Class("Box<>");
        var parameter = new TypeParameter("A", 0, new Scope(null), null);
        var declared = functionOf(closesParameter ? parameter : UnknownType.Instance);
        var supplied = functionOf(UnknownType.Instance);
        var closing = TypeSubstitution.Empty.With(parameter, UnknownType.Instance);

        Assert.Equal(mismatch, AbstractSlotViews.SignatureMismatch(declared, supplied, closing, interner: null) is not null);

        FunctionType functionOf(IMistType argument)
        {
            var construction = new ConstructedType(box, [argument]);
            return inResult ? new FunctionType([integer], construction) : new FunctionType([construction], integer);
        }
    }

    [Fact]
    public void AnIndependentMethodParameterCanStillInferAnErasedFunctionType()
    {
        var scope = new Scope(null);
        var method = new Method("Use", UnknownType.Instance, [], default);
        var parameter = new TypeParameter("T", 0, scope, null) { DeclaringMethod = method };
        method.TypeParametersList.Add(parameter);
        var box = new ConstructedType(HandBuiltModel.Class("Box<>"), [UnknownType.Instance]);
        var view = new FunctionType([], box);

        Assert.False(AbstractSlotViews.CompositeArgumentMismatch(parameter, view, view, requiresIdentity: false));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnOptionalAnswerPreservesTheRepresentationRequiredByItsSlot(bool function, bool closesParameter)
    {
        var built = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<>");
        var parameter = new TypeParameter("A", 0, new Scope(null), null);
        var supplied = optionalOf(UnknownType.Instance);
        var declared = closesParameter ? optionalOf(parameter) : supplied;
        var target = TypeSubstitution.Empty.With(parameter, UnknownType.Instance);

        Assert.Equal(closesParameter, AbstractSlotViews.SignatureMismatch(declared, supplied, target, interner: null) is not null);

        UnionType optionalOf(IMistType argument)
        {
            var value = new ConstructedType(box, [argument]);
            var integer = built.Type("Int32");
            return new UnionType([function ? new FunctionType([value], integer) : value, built.Type("Void")]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATaskInAFunctionSignatureKeepsItsOwnTypeAndChecksTheResult(bool constructedResult)
    {
        var built = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<>");
        var parameter = new TypeParameter("A", 0, new Scope(null), null);
        var declared = functionOf(parameter);
        var supplied = functionOf(UnknownType.Instance);
        var closing = TypeSubstitution.Empty.With(parameter, UnknownType.Instance);

        Assert.Equal(constructedResult, AbstractSlotViews.SignatureMismatch(declared, supplied, closing, interner: null) is not null);

        FunctionType functionOf(IMistType argument)
        {
            var result = constructedResult ? new ConstructedType(box, [argument]) : argument;
            var task = new ConstructedType(built.Type("Task<>"), [result]);
            return new FunctionType([task], built.Type("Int32"));
        }
    }
}