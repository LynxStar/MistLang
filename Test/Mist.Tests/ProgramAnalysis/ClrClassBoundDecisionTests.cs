using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ClrClassBoundDecisionTests
{
    private readonly TypeParameter native = new("T", 0, new Scope(null), declaringType: null) { ClrDeclaresClass = true };
    private readonly TypeParameter forwarding = new("U", 0, new Scope(null), declaringType: null);

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    public void AMistEnumIsRefusedWhereDotNetAsksForAClass(bool native, bool forwarded, bool refused)
    {
        var mode = HandBuiltModel.Enum("Mode", new HandBuiltModel().Type("Int32"));
        mode.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var closing = Closing(native && !forwarded ? this.native : forwarding, mode);

        Assert.Equal(refused, ClrClassBounds.Refused([closing], forwarded ? [Closing(this.native, forwarding)] : []).Any());
    }

    [Fact]
    public void AClassIsAdmitted()
    {
        Assert.Empty(ClrClassBounds.Refused([Closing(native, HandBuiltModel.Class("Cat"))], []));
    }

    private static TypeArgumentClosing Closing(TypeParameter parameter, IMistType argument)
    {
        return new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty);
    }
}