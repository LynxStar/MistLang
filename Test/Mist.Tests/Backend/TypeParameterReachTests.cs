using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class TypeParameterReachTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AParameterAMemberConditionsHasTheDeclaringTypesParameterAsItsSource(bool conditioned, bool associated)
    {
        var box = CloneFragments.Class("Box<>");
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        var named = conditioned ? new TypeParameter("T", 0, box.Scope, box) { EnclosingParameter = item } : item;
        var contract = new AbstractType("IMake", "Probe", new Scope(null), null, null);
        var read = associated ? new AssociatedType(named, new TypeSlot("Output", 0, contract.Scope, contract), contract, []) : named;

        Assert.Same(item, TypeParameterReach.Source(read));
    }
}