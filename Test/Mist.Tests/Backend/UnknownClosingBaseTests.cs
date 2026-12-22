using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.Semantics;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnknownClosingBaseTests
{
    private static readonly HandBuiltModel Model = new();

    [Fact]
    public void ABaseClosedWithUnknown_IsNamedByItsDeclaration()
    {
        var box = UnknownViewDecisionTests.Generic("Box<>", null, "T");
        var closed = new ConstructedType(box, [UnknownType.Instance]);

        Assert.Equal(" : Probe.Box<object>", Bases(closed));
        Assert.Equal(" : Probe.Box<Probe.Box<object>>", Bases(new ConstructedType(box, [closed])));
        Assert.Equal(" : Probe.Box<string>", Bases(new ConstructedType(box, [Model.Type("String")])));
        Assert.Equal("dynamic", TypeNameEmitter.Emit(closed));
    }

    private static string Bases(MistType baseType)
    {
        return TypeBaseList.Emit(HandBuiltModel.Class("Derived", baseType), "Derived", [], []);
    }
}