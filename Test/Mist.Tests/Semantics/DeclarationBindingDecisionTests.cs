using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class DeclarationBindingDecisionTests
{
    [Fact]
    public void TheDeclarationHelperComesFromTheSelectedProgramModelTarget()
    {
        var expected = typeof(DeclarationBindingDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.Equal(expected, typeof(DeclarationBinding).Assembly.GetName().Name);
    }

    [Fact]
    public void AReadySourceBorrowsTheExistingPositionalTypes()
    {
        IMistType[] elements = [UnknownType.Instance, ErrorType.Instance];
        var source = DeclarationBinding.CheckSource(new TupleType(elements), priorFailure: false, targetCount: 2);

        Assert.Equal(DeconstructionSourceStatus.Ready, source.Status);
        Assert.Same(elements, source.Elements);
    }

    [Theory]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, false, true, false, true)]
    [InlineData(false, false, false, false, true)]
    [InlineData(true, true, false, true, false)]
    [InlineData(false, true, false, true, true)]
    public void TargetPlanningKeepsTypeIdentityAndSeparatesTheTwoFailureFlags(
        bool hasElement, bool hasFailedDeclaredType, bool elementFailed, bool typeFailed, bool failed)
    {
        var element = hasElement ? UnknownType.Instance : null;
        var declared = hasFailedDeclaredType ? HandBuiltModel.Class("Declared") : null;
        var target = DeclarationBinding.PlanTarget(element, ErrorType.Instance, declared, hasFailedDeclaredType, elementFailed);
        var expected = (IMistType?)declared ?? element ?? (IMistType)ErrorType.Instance;

        Assert.Same(expected, target.Type);
        Assert.Equal(typeFailed, target.TypeIsFailed);
        Assert.Equal(failed, target.IsFailed);
    }
}