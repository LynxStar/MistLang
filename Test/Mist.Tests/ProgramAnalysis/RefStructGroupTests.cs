using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefStructGroupTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;
    private readonly StructType leaf;

    public RefStructGroupTests()
    {
        contract = fragment.Abstract("IDef");
        leaf = fragment.Struct("Leaf");
        leaf.BaseAbstractTypes.Add(contract);
    }

    private MistType Integer => fragment.Built.Type("Int32");

    [Theory]
    [InlineData("local", true, true)]
    [InlineData("this", true, true)]
    [InlineData("bare", true, true)]
    [InlineData("local", false, false)]
    [InlineData("this", false, false)]
    [InlineData("bare", false, false)]
    public void AMethodGroupOnAnInstance_IsRefusedWhereTheInstanceIsARefStruct(string named, bool isRef, bool refused)
    {
        Shape(isRef);

        AssertBoxed(Group(named, DeclarationFragments.Method(leaf, "Q", Integer)), refused);
    }

    [Theory]
    [InlineData("static")]
    [InlineData("local function")]
    public void AMethodGroupThatHoldsNoInstance_IsAdmittedInARefStruct(string kind)
    {
        Shape(isRef: true);
        var method = new Method("S", Integer, [], DeclarationFragments.Public with { IsStatic = kind == "static" })
        {
            DeclaringType = kind == "static" ? leaf : null,
        };

        AssertBoxed(Group("bare", method), refused: false);
    }

    [Theory]
    [InlineData("this", true, true)]
    [InlineData("bare", true, true)]
    [InlineData("bare", false, false)]
    public void ACallOfADefaultNamingAMethodOfThis_IsRefusedOnARefStruct(string named, bool isRef, bool refused)
    {
        Shape(isRef);
        var called = new Method("D", Integer, [], DeclarationFragments.Public)
        {
            DeclarationNode = HandBuiltModel.Node(25),
            DeclaringType = contract,
            Scope = new MethodScope(contract.Scope),
            Body = HandBuiltModel.Block(LifetimeFragments.Run(Group(named, DeclarationFragments.Method(contract, "Q", Integer), contract))),
        };
        contract.MethodsList.Add(called);
        var node = HandBuiltModel.Node(37);

        AssertBoxed(new InvocationExpression(node, new MemberAccessExpression(node, HandBuiltModel.Literal(leaf), "D", Integer), [], Integer, called, []), refused);
    }

    private void Shape(bool isRef)
    {
        leaf.Modifiers = DeclarationFragments.Public with { IsRef = isRef };
    }

    private FunctionReferenceExpression Group(string named, Method method, MistType? self = null)
    {
        Expression? receiver = named switch
        {
            "local" => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("l", leaf)),
            "this" => new ThisExpression(HandBuiltModel.Node(), self ?? leaf),
            _ => null,
        };
        return new FunctionReferenceExpression(HandBuiltModel.Node(37), receiver, method, new FunctionType([], Integer));
    }

    private void AssertBoxed(Expression use, bool refused)
    {
        var diagnostics = fragment.Built.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(use), owner: leaf);

        Assert.Equal(refused ? ["MIST0250"] : [], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(diagnostics, diagnostic => Assert.Contains("'Leaf' cannot be converted to 'func<int>'", diagnostic.Message, StringComparison.Ordinal));
    }
}