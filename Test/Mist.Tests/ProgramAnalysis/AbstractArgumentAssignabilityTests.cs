using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class AbstractArgumentAssignabilityTests
{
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