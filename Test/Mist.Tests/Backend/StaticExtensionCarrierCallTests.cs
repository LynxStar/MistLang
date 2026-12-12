using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StaticExtensionCarrierCallTests
{
    [Theory]
    [InlineData(false, "global::HolderExtensions.get_Read(value)")]
    [InlineData(true, "global::HolderExtensions.get_Read()")]
    public void PropertyCallsPassAReceiverOnlyForInstanceExtensions(bool isStatic, string expected)
    {
        var built = new HandBuiltModel();
        var holder = HandBuiltModel.Class("Holder");
        var property = new Property("Read", built.Type("Int32"), new MemberModifiers { IsStatic = isStatic });
        Expression receiver = isStatic
            ? new TypeReferenceExpression(HandBuiltModel.Node(), holder)
            : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", holder));
        var access = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, property, "HolderExtensions", property.Type);
        var diagnostics = new DiagnosticBag();

        Assert.Equal(expected, BodyEmitter.Render(access, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void PrimitiveTypeValuesAndTheirReflectedPropertiesKeepTypeofEmission()
    {
        var built = new HandBuiltModel();
        var literal = new TypeLiteralExpression(HandBuiltModel.Node(), built.Type("String"), built.Type("Type"));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), literal, "Name", built.Type("String"));
        var diagnostics = new DiagnosticBag();

        Assert.Equal("typeof(string)", BodyEmitter.Render(literal, diagnostics));
        Assert.Equal("typeof(string).Name", BodyEmitter.Render(access, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void StaticCallsUseTheCarrierWithoutPassingAReceiver(bool promoted, bool genericBlock, bool genericMethod)
    {
        var built = new HandBuiltModel();
        var result = built.Type("Int32");
        var holder = HandBuiltModel.Class("Holder");
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        { ResolvedReceiverType = holder, CarrierName = "HolderExtensions" };
        var source = new Method("Read", result, [new Parameter("value", result)], new MemberModifiers { IsStatic = true })
        { DeclaringBlock = block };
        var method = source;

        if(genericMethod)
        {
            source.TypeParametersList.Add(new TypeParameter("U", 0, block.Scope, null));
        }

        if(genericBlock)
        {
            var receiverParameter = new TypeParameter("T", 0, block.Scope, null);
            block.TypeParametersList.Add(receiverParameter);
            method = new Method("Read", result, source.ParametersList, source.Modifiers)
            {
                SourceDeclaration = source,
                DeclaringBlock = block,
                ClosedBlock = block,
                BlockClosing = TypeSubstitution.ForParameters([receiverParameter], [result]),
            };
            method.TypeParametersList.AddRange(source.TypeParametersList);
        }

        if(promoted)
        {
            built.Model.TaskDrops.RecordDrop(source);
        }

        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), holder);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Read", result,
            genericMethod ? [built.Type("String")] : []);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [HandBuiltModel.Literal(result, 42)], result, method, [result]);
        using var promotion = AsyncPromotion.Enter(built.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitExpression(call, writer, diagnostics);

        var typeArguments = (genericBlock, genericMethod) switch
        {
            (true, true) => "<int, string>",
            (true, false) => "<int>",
            (false, true) => "<string>",
            _ => "",
        };
        Assert.Equal($"{(promoted ? "await " : "")}global::Probe.HolderExtensions.Read{typeArguments}(42)", writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }
}