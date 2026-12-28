using Mist.Generated;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FormattingPurityTests
{
    private const string CallsImpure = "MIST0139";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void AnInterpolationHoleOfAReferenceTheProgramCannotSee_IsFormattedByUnknownCode()
    {
        Refused(fragments.PureMethodInterpolates(new ClassType("StringBuilder", "System.Text", new Scope(null), null, null)), CallsImpure, "'value'");
    }

    [Fact]
    public void AnInterpolationHoleOfATypeDeclaredInMist_PrintsItsTypeName()
    {
        Assert.Empty(fragments.PureMethodInterpolates(new ClassType("Plain", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(37))));
    }

    [Fact]
    public void InterpolationDispatchesToIFormattableToString()
    {
        Refused(fragments.InterpolationDispatchesToIFormattableToString(), CallsImpure, "'value'");
    }

    [Fact]
    public void StringConcatenationFormatsATypeParameterThroughRuntimeToString()
    {
        Refused(fragments.StringConcatenationFormatsATypeParameter(), CallsImpure, "'o'");
    }
}