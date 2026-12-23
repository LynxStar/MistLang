using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class NamedDefaultsTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;
    private readonly Method held;
    private readonly StructType root;
    private readonly StructType leaf;

    public NamedDefaultsTests()
    {
        contract = fragment.Abstract("IHold");
        held = QualifiedFixture.Default(contract, "Held", fragment.Built.Type("Int32"));
        root = fragment.Struct("Root");
        root.BaseAbstractTypes.Add(contract);
        leaf = fragment.Struct("Leaf");
        leaf.BaseType = root;
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("this")]
    [InlineData("group")]
    public void ACallOnSelf_NamesTheDefaultOnItsStructAndOnEachStructThatTakesTheBody(string form)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), leaf);
        using var named = Enter(leaf, form == "group" ? Group(self) : Call(form == "this" ? self : null));
        var below = fragment.Struct("Below");
        below.BaseType = leaf;

        Assert.True(NamedDefaults.Includes(leaf, held));
        Assert.True(NamedDefaults.Includes(below, held));
        Assert.False(NamedDefaults.Includes(root, held));
    }

    [Theory]
    [InlineData("Program", false)]
    [InlineData("Program", true)]
    [InlineData("Root", false)]
    public void ACallOnAValue_NamesTheDefaultOnTheValuesStructAlone(string owner, bool group)
    {
        var value = HandBuiltRefinements.Local(root, "r");
        using var named = Enter(owner == "Root" ? root : fragment.Class(owner), group ? Group(value) : Call(value));

        Assert.True(NamedDefaults.Includes(root, held));
        Assert.False(NamedDefaults.Includes(leaf, held));
    }

    [Fact]
    public void ACallThroughTheAbstractOrAtASelectedClosing_NamesNoStructsDefault()
    {
        var program = fragment.Class("Program");
        using var named = Enter(program, Call(HandBuiltRefinements.Local(contract, "h")), Call(HandBuiltRefinements.Local(leaf, "l"), contract));

        Assert.False(NamedDefaults.Includes(leaf, held));
    }

    private static IDisposable Enter(MistType owner, params Expression[] calls)
    {
        return NamedDefaults.Enter(calls.Select(call => new SourceRoot(call, owner, MistAssembly.Synthetic, Member: null)));
    }

    private FunctionReferenceExpression Group(Expression receiver)
    {
        return new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, held, new FunctionType([], held.ReturnType));
    }

    private InvocationExpression Call(Expression? receiver, AbstractType? closing = null)
    {
        var node = HandBuiltModel.Node();
        Expression target = receiver is null ? new MethodReferenceExpression(node, held) : new MemberAccessExpression(node, receiver, held.Name, held.ReturnType, []);
        return new InvocationExpression(node, target, [], held.ReturnType, held, []) { DefaultClosing = closing };
    }
}