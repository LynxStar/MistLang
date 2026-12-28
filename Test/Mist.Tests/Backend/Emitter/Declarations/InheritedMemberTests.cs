using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Declarations;

[Trait("Tier", "1")]
public sealed class InheritedMemberTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType root = Struct("Root");
    private readonly StructType leaf = Struct("Leaf");
    private readonly AbstractType contract = new("IHold", "Probe", null, null, null);
    private readonly Method label;
    private readonly Method own;
    private readonly Method go;

    public InheritedMemberTests()
    {
        root.Assembly = leaf.Assembly = contract.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        root.BaseAbstractTypes.Add(contract);
        leaf.BaseType = root;
        label = new Method("Label", model.Type("Int32"), [], default) { DeclaringType = contract, Body = Block() };
        own = new Method("Label", label.ReturnType, [], default) { DeclaringType = leaf, Body = Block() };
        go = new Method("Go", label.ReturnType, [], default) { DeclaringType = root, Body = Block() };
        contract.MethodsList.Add(label);
        leaf.MethodsList.Add(own);
        root.MethodsList.Add(go);
    }

    [Fact]
    public void DerivedTableKeepsTheDefaultBesideTheNewAnswer()
    {
        var slot = MethodKey.Plain(label);
        var parent = new MemberTable(root, null, [], [MethodKey.Plain(go), new(label, root, [])], [contract],
            [new(slot, new(label, root, []))]);

        var table = MemberTable.Create(leaf, leaf, parent, [new(slot, MethodKey.Plain(own))]);

        Assert.Equal(3, table.Methods.Length);
        Assert.Contains(new MethodKey(go, leaf, []), table.Methods);
        Assert.Contains(new MethodKey(label, leaf, []), table.Methods);
        Assert.Contains(MethodKey.Plain(own), table.Methods);
        Assert.Equal(MethodKey.Plain(own), Assert.Single(table.Bindings).Target);
    }

    [Fact]
    public void InheritedInstanceFieldsPrecedeLocalFieldsAndExcludeStaticStorage()
    {
        var value = new Field("Value", model.Type("Int32"), default, default) { DeclaringType = root };
        var shared = new Field("Shared", value.Type, default, new MemberModifiers { IsStatic = true }) { DeclaringType = root };
        var tag = new Field("Tag", value.Type, default, default) { DeclaringType = leaf };
        leaf.FieldsList.Add(tag);
        var parent = new MemberTable(root, null, [new(value, value.Type, null), new(shared, shared.Type, null)], [], [], []);

        var table = MemberTable.Create(leaf, leaf, parent, []);

        Assert.Equal([value, tag], table.Fields.Select(field => field.Declaration));
    }

    [Fact]
    public void InheritedSignatureUsesTheWritersTypeArguments()
    {
        var parameter = new TypeParameter("T", 0, new(null), root);
        root.TypeParametersList.Add(parameter);
        var holder = new ConstructedType(root, [model.Type("Int32")]);
        var writer = new MemberTable(holder, null, [], [], [], []);
        var echo = new Method("Echo", parameter, [new Parameter("item", parameter)], default) { DeclaringType = root };

        var signature = new MethodKey(echo, leaf, []).Close(writer);

        Assert.Same(leaf, signature.Key.Owner);
        Assert.Same(model.Type("Int32"), signature.Result);
        Assert.Same(signature.Result, Assert.Single(signature.Parameters));
    }

    [Fact]
    public void BothInheritedBodiesKeepTheTableWhereTheyWereTaken()
    {
        var parent = new MemberTable(root, null, [], [MethodKey.Plain(go), new(label, root, [])], [contract],
            [new(MethodKey.Plain(label), new(label, root, []))]);
        var table = new MemberTable(leaf, parent, [], [], [contract], []);

        Assert.Same(parent, ProgramFacts.Writer(table, go));
        Assert.Same(parent, ProgramFacts.Writer(table, label));
        Assert.Same(table, ProgramFacts.Writer(table, own));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InheritedGoCallsTheWritersDefaultWithEitherReceiverSpelling(bool explicitReceiver)
    {
        var writer = new MemberTable(root, null, [], [], [contract], [new(MethodKey.Plain(label), new(label, root, []))]);
        Expression callee = explicitReceiver
            ? new MemberAccessExpression(Node(), new ThisExpression(Node(), root), label.Name, label.ReturnType)
            : new MethodReferenceExpression(Node(), label);
        var invocation = new InvocationExpression(Node(), callee, [], label.ReturnType, label, []);

        var lowered = Lower(go, writer, invocation);

        Assert.Equal(new MethodKey(label, leaf, []), Assert.Single(lowered.References.Calls));
        Assert.True(lowered.Block.Statements is [Declare { Initial: Call { Receiver: LocalPlace } }, Return]);
    }

    [Fact]
    public void InheritedDefaultCallsTheSelectedBodyAndPassesTheClosedReceiver()
    {
        var taking = new Method("Taking", label.ReturnType, [new Parameter("who", contract)], default) { DeclaringType = contract };
        var writer = new MemberTable(root, null, [], [], [contract], [new(MethodKey.Plain(taking), new(taking, root, []))]);
        var invocation = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), taking),
            [new ThisExpression(Node(), contract)], label.ReturnType, taking, [contract]);

        var lowered = Lower(label, writer, invocation);

        Assert.Equal(new MethodKey(taking, leaf, []), Assert.Single(lowered.References.Calls));
        Assert.True(lowered.Block.Statements is [Declare { Initial: Backends.CSharpTranspiler.Emitter.Data.Convert { Kind: ConvertKind.Upcast } }, Declare { Initial: Call }, Return]);
        Assert.Same(leaf, lowered.Self!.Type);
    }

    [Fact]
    public void DefaultCallingARequiredSlotReachesItsConcreteFiller()
    {
        var slot = new Method("Name", label.ReturnType, [], default) { DeclaringType = contract };
        var answer = new Method("Name", label.ReturnType, [], default) { DeclaringType = root };
        var writer = new MemberTable(root, null, [], [], [contract], [new(MethodKey.Plain(slot), MethodKey.Plain(answer))]);

        Assert.Equal(new MethodKey(answer, leaf, []), ProgramFacts.Resolve(new MethodKey(slot, leaf, []), writer));
    }

    [Fact]
    public void CallThroughAChildAbstractNamesTheSlotWhereItWasDeclared()
    {
        var child = new AbstractType("IChild", "Probe", null, null, null);
        child.BaseAbstractTypes.Add(contract);

        var target = ProgramFacts.Resolve(new MethodKey(label, child, []), writer: null);

        Assert.Equal(MethodKey.Plain(label), target);
    }

    private LoweredBody Lower(Method method, MemberTable writer, InvocationExpression invocation)
    {
        var body = Block(new ReturnStatement(invocation, method.ReturnType));
        return BodyLowering.Lower(TestRequests.Create(method, body, TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), model.Type("Boolean"), model.Type("Int32"), receiver: leaf, writer: writer));
    }
}