using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefStructReceiverTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;
    private readonly StructType root;

    public RefStructReceiverTests()
    {
        contract = fragment.Abstract("IDef");
        root = fragment.Struct("Root");
        root.BaseAbstractTypes.Add(contract);
    }

    private MistType Integer => fragment.Built.Type("Int32");

    [Theory]
    [InlineData("abstract", true, "IDef")]
    [InlineData("unknown", true, "unknown")]
    [InlineData("abstract", false, null)]
    [InlineData("base", true, null)]
    [InlineData("itself", true, null)]
    public void ACallOfAnExtension_IsRefusedWhereItTakesARefStructAsAnAbstract(string extended, bool isRef, string? target)
    {
        var receiver = Leaf(isRef);

        AssertBoxed(Call(receiver, Extension(Extended(extended, receiver), "Ext")), target);
    }

    [Theory]
    [InlineData("abstract", true, "IDef")]
    [InlineData("abstract", false, null)]
    [InlineData("base", true, null)]
    public void AReadOfAnExtensionProperty_IsRefusedWhereItTakesARefStructAsAnAbstract(string extended, bool isRef, string? target)
    {
        var receiver = Leaf(isRef);
        var read = new ExtensionPropertyAccessExpression(
            HandBuiltModel.Node(37), HandBuiltModel.Literal(receiver), new Property("P", Integer, DeclarationFragments.Public), "Carrier", Integer)
        {
            Block = Block(Extended(extended, receiver)),
        };

        AssertBoxed(read, target);
    }

    [Fact]
    public void AStaticExtension_TakesNoReceiverToBox()
    {
        AssertBoxed(Call(Leaf(isRef: true), Extension(contract, "Make", isStatic: true)), null);
    }

    [Theory]
    [InlineData("ToString", 0, true, null)]
    [InlineData("ToString", 0, false, "unknown")]
    [InlineData("GetHashCode", 0, true, null)]
    [InlineData("GetHashCode", 0, false, "unknown")]
    [InlineData("Equals", 1, true, null)]
    [InlineData("Equals", 1, false, "unknown")]
    public void AnExtensionShapedLikeAMemberOfObject_IsLeftToTheMemberTheReceiverHas(string name, int parameters, bool hasMember, string? target)
    {
        var receiver = Leaf(isRef: true);
        var extension = Extension(UnknownType.Instance, name, parameters: parameters);
        if(hasMember)
        {
            receiver.MethodsList.Add(new Method(name, Integer, [.. extension.ParametersList], DeclarationFragments.Public) { DeclaringType = receiver });
        }

        AssertBoxed(Call(receiver, extension), target);
    }

    [Fact]
    public void ADotNetExtension_IsLeftToTheMemberASpanHasInstead()
    {
        var projected = new Method("ToArray", Integer, [], DeclarationFragments.Public)
        {
            ProjectedBlock = Block(contract),
            ClrReceiver = new ParameterModifier(),
        };

        AssertBoxed(Call(Leaf(isRef: true), projected), null);
    }

    [Fact]
    public void AnExtensionOfAGenericAbstract_IsNamedAtTheClosingTheReceiverGivesIt()
    {
        var generic = fragment.Abstract("ISeq");
        var parameter = DeclarationFragments.Parameter(generic, generic.Scope, "T");
        var receiver = Leaf(isRef: true);
        receiver.BaseAbstractTypes.Add(new ConstructedType(generic, [Integer]));
        var block = Block(new ConstructedType(generic, [parameter]));
        var method = new Method("Ext", Integer, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            BlockClosing = TypeSubstitution.ForParameters([parameter], [Integer]),
        };

        AssertBoxed(Call(receiver, method), "ISeq<int>");
    }

    private StructType Leaf(bool isRef)
    {
        var leaf = fragment.Struct("Leaf");
        leaf.Modifiers = DeclarationFragments.Public with { IsRef = isRef };
        leaf.BaseType = root;
        leaf.BaseAbstractTypes.Add(contract);
        return leaf;
    }

    private IMistType Extended(string extended, StructType receiver)
    {
        return extended switch
        {
            "abstract" => contract,
            "base" => root,
            "itself" => receiver,
            _ => UnknownType.Instance,
        };
    }

    private static ExtensionBlock Block(IMistType extended)
    {
        return new ExtensionBlock("self", "Probe", new Scope(null), DeclarationFragments.At<Generated.ExtensionBlockDeclarationNode>())
        {
            ResolvedReceiverType = extended,
        };
    }

    private Method Extension(IMistType extended, string name, bool isStatic = false, int parameters = 0)
    {
        return new Method(name, Integer, [.. Enumerable.Range(0, parameters).Select(i => new Parameter($"p{i}", Integer))],
            DeclarationFragments.Public with { IsStatic = isStatic })
        {
            DeclaringBlock = Block(extended),
        };
    }

    private InvocationExpression Call(StructType receiver, Method method)
    {
        var node = HandBuiltModel.Node(37);
        return new InvocationExpression(node, new MemberAccessExpression(node, HandBuiltModel.Literal(receiver), method.Name, Integer),
            [.. method.ParametersList.Select(parameter => HandBuiltModel.Literal(parameter.Type, 3))], Integer, method, []);
    }

    private void AssertBoxed(Expression use, string? target)
    {
        var diagnostics = fragment.Built.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(use));

        if(target is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var refused = Assert.Single(diagnostics);
        Assert.Equal("MIST0250", refused.Number.Value);
        Assert.Equal(38, refused.Position().Start.Column);
        Assert.Contains($"'Leaf' cannot be converted to '{target}'", refused.Message, StringComparison.Ordinal);
    }
}