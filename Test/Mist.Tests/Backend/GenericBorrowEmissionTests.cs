using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class GenericBorrowEmissionTests
{
    [Theory]
    [InlineData("linear type parameter")]
    [InlineData("affine type parameter")]
    public void AnAsyncNoncopyableGenericBorrowForwardsTheLendersCell(string shape)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type(shape);
        var parameter = LendingConventionTests.Declared(open, "borrowed");
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var method = new Method("Later", f.Int32, [parameter], modifiers)
        {
            TypeParametersList = { open },
            Body = HandBuiltModel.Block(),
        };
        var incoming = Owned("value", open, OwnershipKind.Borrowed);
        var body = HandBuiltModel.Block(Run(f.Call(method, Ref(new LocalVariable("value", open) { Parameter = incoming }))));
        var caller = new Method("Forward", f.Int32, [incoming], modifiers) { Body = body };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        BodyEmitter.EmitMethodBody(caller, body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.EndsWith("StrongBox<T> p", ParameterEmitter.Emit([parameter], diagnostics, method: method));
        Assert.Contains("Later(value)", writer.ToString());
    }

    [Theory]
    [InlineData("readonly ref", "scoped MistGenericReadonlyLoan<T>", "new MistGenericReadonlyLoan<int>(in value)")]
    [InlineData("borrowed ref", "ref T", "ref value")]
    public void AnExplicitReferenceOverloadStaysDistinctFromAGenericBorrow(string tier, string declaration, string argument)
    {
        var f = new LifetimeFragments();
        var diagnostics = new DiagnosticBag();
        var value = Ref(new LocalVariable("value", f.Int32));
        var borrow = overload("borrowed");
        var other = overload(tier);

        Assert.Contains("Read<T>(Mist.Emission.CSharp.__Borrow __borrow0, scoped ref T p)", MethodEmitter.EmitSignature(borrow, diagnostics));
        Assert.Contains($"Read<T>({declaration} p)", MethodEmitter.EmitSignature(other, diagnostics));
        Assert.Equal("Read<int>(default(Mist.Emission.CSharp.__Borrow), ref (new int[] { value })[0])", call(borrow));
        Assert.Equal($"Read<int>({argument})", call(other));
        Assert.Empty(diagnostics.ToImmutableArray());

        Method overload(string kind)
        {
            var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
            var method = new Method("Read", f.Int32, [LendingConventionTests.Declared(open, kind)], new MemberModifiers { IsStatic = true })
            {
                DeclaringType = f.Sink,
                TypeParametersList = { open },
            };
            f.Sink.MethodsList.Add(method);
            return method;
        }

        string call(Method method)
        {
            var receiver = new MethodReferenceExpression(HandBuiltModel.Node(), method, [f.Int32]);
            var invocation = new InvocationExpression(HandBuiltModel.Node(), receiver, [value], f.Int32, method, [f.Int32]);
            return BodyEmitter.Render(invocation, diagnostics);
        }
    }
}