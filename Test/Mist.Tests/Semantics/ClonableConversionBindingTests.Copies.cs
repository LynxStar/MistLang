using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed partial class ClonableConversionBindingTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void ACastToAnInstanceOfAGenericNewtype_RunsTheNewtypesCloneTypedAtThatInstance()
    {
        var fragments = new BindingFragments();
        var fixture = WrittenClone(fragments, "Celled", "Int32");
        NewtypeConversions.Synthesize(fixture.Clone, fragments.Built.Interner);
        _ = BindOriginalOperand(fragments, "cell", fixture.SourceType);

        var cast = Assert.IsType<CastExpression>(BindLocal(fragments, "var entered = (Celled<int>)cell;").Initializer);
        var conversion = Assert.IsType<CastOperator>(cast.Operator);

        Assert.Equal("Probe.Celled<>", conversion.ClonesThrough?.DeclaringType?.FullyQualifiedName);
        Assert.Equal("Probe.Celled<C>", conversion.TargetType.FullyQualifiedName);
        Assert.Equal("Probe.Cell<C>", conversion.SourceParameter.Type.FullyQualifiedName);
        Assert.Equal("Probe.Celled<Int32>", cast.Type.FullyQualifiedName);
        Assert.True(conversion.IsCalled);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStaticTheCloneReads_IsTheBodysOwnTypesNotTheOperands()
    {
        var fragments = new BindingFragments();
        var fixture = WrittenClone(fragments, "Jaguar");
        NewtypeConversions.Synthesize(fixture.Clone, fragments.Built.Interner);
        NewtypeConversions.Bind(fixture.Clone, fragments.Builder);

        var toTiger = Assert.Single(fixture.Clone.CastOperatorsList, conversion => conversion.TargetType.FullyQualifiedName == "Probe.Tiger");
        var counter = Assert.IsType<ExpressionStatement>(toTiger.Body!.Statements[0]).Expression;
        var assignment = Assert.IsType<AssignmentExpression>(counter);

        Assert.Equal("Probe.Tiger", Assert.IsType<FieldReferenceExpression>(assignment.Target).Field.DeclaringType?.FullyQualifiedName);
    }
}