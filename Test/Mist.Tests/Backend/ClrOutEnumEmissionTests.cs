using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ClrOutEnumEmissionTests : IDisposable
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType store = HandBuiltModel.Class("Store");

    public ClrOutEnumEmissionTests()
    {
        ClrOutEnums.Reset();
        BodyEmitter.ResetTemporaries();
    }

    public void Dispose()
    {
        ClrOutEnums.Reset();
        BodyEmitter.ResetTemporaries();
    }

    [Theory]
    [InlineData("Boolean", "MistOut.Settle(MistOut.Open<Probe.Mode>(out var __e1), Probe.Store.Try(out MistOut.Into(ref m, ref __e1)), __e1)")]
    [InlineData("Int32", "Probe.Store.Try(out MistOut.Into(ref m))")]
    public void AnAnswerOfFalseSaysWhetherTheEnumIsThere(string answer, string expected)
    {
        Assert.Equal(expected, Render(answer, MistAssemblyKind.Self));
        Assert.True(ClrOutEnums.Used());
    }

    [Fact]
    public void AnyOtherOutIsPassedAsItIs()
    {
        Assert.Equal("Probe.Store.Try(out m)", Render("Boolean", MistAssemblyKind.Ambient));
        Assert.False(ClrOutEnums.Used());
    }

    private string Render(string answer, MistAssemblyKind kind)
    {
        store.Assembly = new MistAssembly("Clr", MistAssemblyKind.Ambient);
        var mode = new EnumType("Mode", "Probe", null, null, null) { Assembly = new MistAssembly("Probe", kind), UnderlyingType = built.Type("Int32") };
        var optional = new UnionType([mode, built.Type("Void")]);
        var parameter = new Parameter("found", mode, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Out)) { ClrLeavesNull = true };
        var method = new Method("Try", built.Type(answer), [parameter], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = store };
        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), store);
        var call = new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Try", method.ReturnType, member: new MethodGroupResult([method])),
            [new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("m", optional))], method.ReturnType, method, [optional]);
        return BodyEmitter.Render(call, new DiagnosticBag());
    }
}