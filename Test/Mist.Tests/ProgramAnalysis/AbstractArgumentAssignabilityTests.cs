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
}