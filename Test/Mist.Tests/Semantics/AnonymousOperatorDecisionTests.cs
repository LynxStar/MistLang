using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class AnonymousOperatorDecisionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualityRefusesNamesakeTypesInsideTupleMembers(bool inequality)
    {
        var alphaPoint = new ClassType("Point", "Alpha", null, null, null);
        var betaPoint = new ClassType("Point", "Beta", null, null, null);
        var number = ResolveWellKnown(WellKnownTypes.Int32);
        var left = new AnonymousType(["P"], [new TupleType([alphaPoint, number])]);
        var right = new AnonymousType(["P"], [new TupleType([betaPoint, number])]);
        var op = inequality ? BinaryOperatorKind.NotEqual : BinaryOperatorKind.Equal;

        Assert.Null(OperatorAdmissibility.ResultType(op, left, right, ResolveWellKnown));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualityAdmitsTupleMembersWithDifferentElementLabels(bool inequality)
    {
        var number = ResolveWellKnown(WellKnownTypes.Int32);
        var tuple = new TupleType([number, number]);
        var left = new AnonymousType(["P"], [new NamedTupleType(tuple, ["X", "Y"])]);
        var right = new AnonymousType(["P"], [new NamedTupleType(tuple, ["A", "B"])]);
        var op = inequality ? BinaryOperatorKind.NotEqual : BinaryOperatorKind.Equal;

        var result = OperatorAdmissibility.ResultType(op, left, right, ResolveWellKnown);

        Assert.Equal(WellKnownTypes.Boolean.FullyQualifiedName, result?.FullyQualifiedName);
    }

    private static IMistType ResolveWellKnown(WellKnownType type)
    {
        return new ClassType(type.Name, type.Namespace, null, null, null);
    }
}