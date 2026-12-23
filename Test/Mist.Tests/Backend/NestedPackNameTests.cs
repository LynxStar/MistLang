using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class NestedPackNameTests
{
    [Theory]
    [InlineData(0, "Probe.Outer_0<TKey>.Kin")]
    [InlineData(1, "Probe.Outer_1<TKey, T1>.Kin")]
    [InlineData(2, "Probe.Outer_2<TKey, T1, T2>.Kin")]
    public void ATypeNestedInAPackFamily_IsNamedThroughTheWidthInScope(int width, string expected)
    {
        var self = new HandBuiltModel().Model.AddSelfAssembly("probe");
        var outer = HandBuiltModel.Class("Outer<>");
        _ = DeclarationFragments.Parameter(outer, outer.Scope, "TKey");
        var pack = new TypeParameter("Ts", 1, outer.Scope, outer) { PackKind = TypePackKind.Unbracketed };
        outer.TypeParametersList.Add(pack);
        var kin = new StructType("Kin", "Probe", new Scope(outer.Scope), outer, null) { Assembly = self };

        using(Monomorph.For([pack], [width])!.Enter())
        {
            Assert.Equal(expected, TypeNameEmitter.Emit(kin));
            Assert.Equal(expected, TypeNameEmitter.Emit(new ConstructedType(kin, [], new ConstructedType(outer, outer.TypeParametersList))));
        }
    }
}