using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefStructDefaultCallTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;

    public RefStructDefaultCallTests()
    {
        contract = fragment.Abstract("IDef");
    }

    private MistType Integer => fragment.Built.Type("Int32");

    private ThisExpression This => new(HandBuiltModel.Node(), contract);

    [Theory]
    [InlineData("stored", true, true)]
    [InlineData("stored", false, false)]
    [InlineData("type test that binds", true, true)]
    [InlineData("type test", true, false)]
    [InlineData("receiver", true, false)]
    public void ACallOfADefaultOnARefStruct_IsRefusedWhereTheDefaultUsesThisAsTheAbstract(string use, bool isRef, bool refused)
    {
        var called = Default("D", Using(use));
        var type = Structure(isRef);

        AssertCall(called, type, refused);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ADefaultCallingSuchADefaultOnThis_IsRefusedUnlessTheRefStructAnswersThatOne(bool answered, bool refused)
    {
        var called = Default("D", Calling(Default("Inner", Using("stored"))));
        var type = Structure(isRef: true);
        if(answered)
        {
            _ = DeclarationFragments.Method(type, "Inner", Integer);
        }

        AssertCall(called, type, refused);
    }

    [Fact]
    public void ACallOfADefaultWhoseSlotAWithBlockMaps_IsRefusedToo()
    {
        var called = Default("D", Using("stored"));
        var root = Structure(isRef: false);
        var type = Structure(isRef: true);
        type.BaseAbstractTypes.Clear();
        type.BaseType = root;
        type.ConformancesList.Add(new ConformanceDeclaration(type, contract, "Filling",
            [new MethodMapping(DeclarationFragments.Method(type, "Z", Integer), called, contract)], [], HandBuiltModel.Node(70)));

        AssertCall(called, type, refused: true);
    }

    [Fact]
    public void ARefStructTakingSuchADefault_IsAdmittedAndAnswersItWithoutItsBody()
    {
        _ = Default("D", Using("stored"));
        var type = Structure(isRef: true);

        var answer = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList));

        Assert.True(answer is { Explicit: true, Unreached: true });
        Assert.Empty(fragment.Run(new RefStructPositionAnalyzer()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMappingNamingSuchADefault_IsAnsweredWithoutIt(bool mappedAway)
    {
        var called = Default("D", Using("stored"));
        var type = Structure(isRef: true);
        if(mappedAway)
        {
            type.BaseAbstractTypes.Clear();
            type.BaseType = Structure(isRef: false);
            type.ConformancesList.Add(new ConformanceDeclaration(type, contract, "Filling",
                [new MethodMapping(DeclarationFragments.Method(type, "Z", Integer), called, contract)], [], HandBuiltModel.Node(60)));
        }

        var target = fragment.Abstract("ITarget");
        type.ConformancesList.Add(new ConformanceDeclaration(type, target, "Filling",
            [new MethodMapping(called, DeclarationFragments.Method(target, "E", Integer), target)], [], HandBuiltModel.Node(70)));
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());

        Assert.Contains("ITarget.E() => throw new", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(DefaultMemberDuplication.For(type, type.MethodsList), entry => entry.GeneratedName is not null);
    }

    private void AssertCall(Method called, StructType type, bool refused)
    {
        var node = HandBuiltModel.Node(37);
        var call = new InvocationExpression(node, new MemberAccessExpression(node, HandBuiltModel.Literal(type), "D", Integer), [], Integer, called, []);

        var diagnostics = fragment.Built.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(call));

        Assert.Equal(refused ? ["MIST0250"] : [], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(diagnostics, diagnostic => Assert.Contains("cannot be converted to 'IDef'", diagnostic.Message, StringComparison.Ordinal));
    }

    private Method Default(string name, Block body)
    {
        var method = new Method(name, Integer, [], DeclarationFragments.Public)
        {
            DeclarationNode = HandBuiltModel.Node(25),
            DeclaringType = contract,
            Scope = new MethodScope(contract.Scope),
            Body = body,
        };
        contract.MethodsList.Add(method);
        return method;
    }

    private Block Using(string use)
    {
        var tested = new TypeTestPattern(HandBuiltModel.Node(), contract, use == "type test" ? null : new LocalVariable("t", contract));

        return use switch
        {
            "stored" => HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("self", contract), This)),
            "receiver" => HandBuiltModel.Block(LifetimeFragments.Run(new MemberAccessExpression(HandBuiltModel.Node(), This, "D", Integer))),
            _ => HandBuiltModel.Block(LifetimeFragments.Run(new IsPatternExpression(HandBuiltModel.Node(), This, tested, fragment.Built.Type("Boolean")))),
        };
    }

    private Block Calling(Method inner)
    {
        var node = HandBuiltModel.Node();
        return HandBuiltModel.Block(LifetimeFragments.Run(new InvocationExpression(node, new MethodReferenceExpression(node, inner), [], Integer, inner, [])));
    }

    private StructType Structure(bool isRef)
    {
        var type = new StructType("Leaf", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsRef = isRef },
        };
        type.BaseAbstractTypes.Add(contract);
        fragment.Types.Add(type);
        return type;
    }
}