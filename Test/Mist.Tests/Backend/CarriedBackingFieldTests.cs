using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CarriedBackingFieldTests
{
    private readonly LifetimeFragments f = new();
    private readonly CSharpWriter writer = new();
    private readonly DiagnosticBag diagnostics = new();

    [Fact]
    public void AStructLocalFunctionLeavesTheBackingFieldKeywordBare()
    {
        var type = HandBuiltModel.Struct("Gauge");
        var read = Reader(type);
        var local = new Method("Read", f.Int32, [], default) { Body = read.Body };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(local, []));
        var method = f.Function("Run", body);
        using var signatures = StructReceivers.Enter(new Signatures(
            new Dictionary<object, MemberSignature> { [local] = MemberSignature.Nothing with { Level = ThisTier.ReadonlyRef } },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));

        BodyEmitter.EmitMethodBody(method, body, writer, diagnostics, owner: type);

        Assert.Contains("Read(in Gauge @this)", writer.ToString());
        AssertKeyword();
    }

    [Fact]
    public void ACloneConversionLeavesTheBackingFieldKeywordBare()
    {
        var clone = HandBuiltModel.Class("Copy");
        var field = new Property("Value", clone, default) { DeclaringType = f.Box, Getter = new PropertyAccessor { IsAuto = true } };
        var conversion = new CastOperator(clone, new Parameter("value", f.Box), false, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = clone,
            Body = HandBuiltModel.Block(LifetimeFragments.Return(new BackingFieldReferenceExpression(HandBuiltModel.Node(), field))),
        };

        CloneConversionEmitter.Emit(conversion, writer, diagnostics);

        Assert.Contains("operator Copy(Box @this)", writer.ToString());
        AssertKeyword();
    }

    [Fact]
    public void AnIntrinsicMemberLeavesTheBackingFieldKeywordBare()
    {
        f.Box.MethodsList.Clear();
        f.Box.MethodsList.Add(Reader(f.Box));

        IntrinsicMemberEmitter.Emit([f.Box], writer, diagnostics);

        Assert.Contains("extension(Box @this)", writer.ToString());
        AssertKeyword();
    }

    private Method Reader(ConcreteType owner)
    {
        var property = new Property("Value", f.Int32, default) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } };
        return new Method("Read", f.Int32, [], default)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(LifetimeFragments.Return(new BackingFieldReferenceExpression(HandBuiltModel.Node(), property))),
        };
    }

    private void AssertKeyword()
    {
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("return field;", writer.ToString());
    }
}