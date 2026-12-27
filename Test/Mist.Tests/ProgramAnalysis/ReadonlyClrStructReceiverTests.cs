using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReadonlyClrStructReceiverTests
{
    public enum Declarer
    {
        TheStruct,
        ObjectClass,
        AnExtensionBlock,
    }

    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(Declarer.TheStruct, true, true, true, true)]
    [InlineData(Declarer.TheStruct, false, true, true, false)]
    [InlineData(Declarer.TheStruct, true, true, false, false)]
    [InlineData(Declarer.ObjectClass, true, true, true, true)]
    [InlineData(Declarer.ObjectClass, false, true, true, false)]
    [InlineData(Declarer.ObjectClass, true, false, true, false)]
    [InlineData(Declarer.ObjectClass, true, true, false, false)]
    [InlineData(Declarer.AnExtensionBlock, true, true, true, false)]
    public void AReadonlyParameterAdmitsAClrMemberOnlyOfAClrReadonlyStruct(
        Declarer declarer, bool structIsReadonly, bool structIsClr, bool memberIsClr, bool admitted)
    {
        var type = Struct(structIsReadonly, structIsClr);
        var method = Method(declarer, type, memberIsClr);
        var receiver = ReadonlyParameter(type);
        var node = HandBuiltModel.Node();
        var call = new InvocationExpression(
            node, new MemberAccessExpression(node, receiver, method.Name, type), [], type, method, []);
        var group = new FunctionReferenceExpression(node, receiver, method, new FunctionType([], type, isPure: false));
        var loop = new ForEachStatement(new LocalVariable("item", type), receiver, HandBuiltModel.Block()) { GetEnumerator = method };

        var refusals = new[]
        {
            ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false, includeDirectParameters: true),
            Implicit(group),
            Implicit(loop),
        };

        Assert.All(refusals, refusal => Assert.Equal(admitted ? null : "MIST0253", refusal?.Diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(ByRefDirection.None, true)]
    [InlineData(ByRefDirection.In, true)]
    [InlineData(ByRefDirection.Ref, false)]
    [InlineData(ByRefDirection.Out, false)]
    public void AClrMemberThatWritesThroughAnArgumentIsNotAdmitted(ByRefDirection direction, bool admitted)
    {
        var type = Struct(isReadonly: true, isClr: true);
        var modifier = new ParameterModifier(direction == ByRefDirection.In, direction != ByRefDirection.None, OwnershipKind.Unrestricted, direction);
        var method = new Method("Read", type, [new Parameter("x", type, modifier)], new MemberModifiers { IsClrProjected = true }) { DeclaringType = type };
        var node = HandBuiltModel.Node();
        var call = new InvocationExpression(
            node, new MemberAccessExpression(node, ReadonlyParameter(type), method.Name, type), [], type, method, [type]);

        var refusal = ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false, includeDirectParameters: true);

        Assert.Equal(admitted ? null : "MIST0253", refusal?.Diagnostic.Number.Value);
    }

    [Fact]
    public void AMemberOfAClrReadonlyStructKeepsNoPromiseAReadonlyScopeCouldUse()
    {
        var type = Struct(isReadonly: true, isClr: true);

        Assert.False(new ReadonlyInference(new FlowGraphs()).IsReadonly(Method(Declarer.TheStruct, type, isClr: true)));
    }

    private static ReadonlyCall? Implicit(object site)
    {
        return ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(), site, null, _ => false, _ => false, _ => false, includeDirectParameters: true);
    }

    private static StructType Struct(bool isReadonly, bool isClr)
    {
        var type = HandBuiltModel.Struct("Span");
        type.Modifiers = new MemberModifiers { IsReadonly = isReadonly };
        type.ClrMetadataName = isClr ? "Probe.Span" : null;
        return type;
    }

    private Method Method(Declarer declarer, StructType type, bool isClr)
    {
        MemberType? declaring = declarer switch
        {
            Declarer.TheStruct => type,
            Declarer.ObjectClass => HandBuiltModel.Class("Object"),
            _ => null,
        };

        return new Method("Read", built.Type("Int32"), [], new MemberModifiers { IsClrProjected = isClr }) { DeclaringType = declaring };
    }

    private static LocalReferenceExpression ReadonlyParameter(IMistType type)
    {
        var parameter = new Parameter("p", type, new ParameterModifier(true, false, OwnershipKind.Unrestricted, ByRefDirection.None));
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("p", type) { Parameter = parameter });
    }
}