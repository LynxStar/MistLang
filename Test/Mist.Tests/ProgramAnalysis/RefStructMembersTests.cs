using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefStructMembersTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;
    private readonly StructType root;
    private readonly StructType leaf;

    public RefStructMembersTests()
    {
        contract = fragment.Abstract("IDef");
        root = Structure("Root", isRef: false);
        root.BaseAbstractTypes.Add(contract);
        leaf = Structure("Leaf", isRef: true);
        leaf.BaseType = root;
    }

    private MistType Integer => fragment.Built.Type("Int32");

    private ThisExpression This => new(HandBuiltModel.Node(), root);

    [Theory]
    [InlineData("stored")]
    [InlineData("optional")]
    [InlineData("union")]
    [InlineData("tuple")]
    [InlineData("cast")]
    [InlineData("type test that binds")]
    [InlineData("negated type test")]
    [InlineData("type test beside a pattern")]
    [InlineData("type test with members")]
    [InlineData("type test in a switch")]
    [InlineData("group")]
    public void AnInheritedBodyUsingThisAsAnAbstract_IsRefusedAtTheCallAndCopiedWithoutTheBody(string use)
    {
        var inherited = Inherit("M", Using(use));

        AssertRefused(Call(inherited), refused: true);
        AssertRefused(HandBuiltModel.Block(), refused: false);
        Assert.Contains("throw new System.Diagnostics.UnreachableException();", Emitted(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("base")]
    [InlineData("union with the base")]
    [InlineData("type test")]
    [InlineData("static group")]
    public void AnInheritedBodyThatTakesACopyOfTheBase_StaysCallable(string use)
    {
        var inherited = Inherit("M", Using(use));

        AssertRefused(Call(inherited), refused: false);
        Assert.DoesNotContain("UnreachableException", Emitted(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheBaseItselfAndAStructDerivingFromIt_KeepTheMember()
    {
        var inherited = Inherit("M", Using("stored"));
        leaf.Modifiers = DeclarationFragments.Public;

        AssertRefused(Call(inherited), refused: false);
        Assert.DoesNotContain("UnreachableException", Emitted(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnInheritedBodyCallingSuchAMember_IsRefusedToo()
    {
        var node = HandBuiltModel.Node();
        var inner = Inherit("Inner", Using("stored"));
        var outer = Inherit("Outer", HandBuiltModel.Block(LifetimeFragments.Run(
            new InvocationExpression(node, new MethodReferenceExpression(node, inner), [], Integer, inner, []))));

        AssertRefused(Call(outer), refused: true);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnInheritedBodyCallingADefaultThatBoxes_IsRefusedUnlessTheRefStructAnswersTheDefault(bool answered, bool refused)
    {
        var node = HandBuiltModel.Node();
        var called = Member(contract, "D", HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("s", contract), new ThisExpression(node, contract))));
        var outer = Inherit("Outer", HandBuiltModel.Block(LifetimeFragments.Run(
            new InvocationExpression(node, new MethodReferenceExpression(node, called), [], Integer, called, []))));
        if(answered)
        {
            _ = DeclarationFragments.Method(leaf, "D", Integer);
        }

        AssertRefused(Call(outer), refused);
    }

    [Fact]
    public void ADefaultCallingASlotSuchAMemberFills_IsRefused()
    {
        var node = HandBuiltModel.Node();
        var slot = DeclarationFragments.Method(contract, "M", Integer);
        var called = Member(contract, "D", HandBuiltModel.Block(LifetimeFragments.Run(
            new InvocationExpression(node, new MethodReferenceExpression(node, slot), [], Integer, slot, []))));
        _ = Inherit("M", Using("stored"));

        AssertRefused(Call(called), refused: true);
    }

    [Theory]
    [InlineData("read", true, false, true)]
    [InlineData("read", false, true, false)]
    [InlineData("write", true, false, false)]
    [InlineData("write", false, true, true)]
    [InlineData("initializer", false, true, true)]
    [InlineData("initializer", true, false, false)]
    [InlineData("subpattern", true, false, true)]
    [InlineData("subpattern", false, true, false)]
    public void AUseOfAnInheritedProperty_IsRefusedWhereItRunsTheAccessorThatBoxes(string use, bool getterBoxes, bool setterBoxes, bool refused)
    {
        var property = new Property("P", Integer, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Body = getterBoxes ? Using("stored") : HandBuiltModel.Block() },
            Setter = new PropertyAccessor { Body = setterBoxes ? Using("stored") : HandBuiltModel.Block() },
        };
        root.PropertiesList.Add(property);
        var node = HandBuiltModel.Node(37);
        var member = new PropertyResult(property, root, []);
        var access = new MemberAccessExpression(node, HandBuiltModel.Literal(leaf), "P", Integer, member: member);
        var value = HandBuiltModel.Literal(Integer, 1);

        AssertRefused(LifetimeFragments.Run(use switch
        {
            "read" => access,
            "write" => new AssignmentExpression(node, access, value, Integer),
            "initializer" => new NewExpression(HandBuiltModel.Node(), leaf, [], null, [new ObjectInitializerAssignment(node, "P", value, Integer, member: member)], null),
            _ => new IsPatternExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(leaf), new PropertyPattern(HandBuiltModel.Node(), leaf,
                [new PropertySubpattern(node, "P", new CatchAllPattern(HandBuiltModel.Node(), Integer, null), Integer, member)]), fragment.Built.Type("Boolean")),
        }), refused);
    }

    [Theory]
    [InlineData("Drop", true)]
    [InlineData("Clone", true)]
    [InlineData("Other", false)]
    public void AMemberThatRunsWithoutACall_IsRefusedAtTheDeclaration(string name, bool refused)
    {
        _ = Inherit(name, Using("stored"));

        AssertRefused(HandBuiltModel.Block(), refused, at: 11);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConstructorChainingToABaseConstructorThatBoxes_IsRefused(bool boxes)
    {
        var chained = new Constructor("Root", fragment.Built.Type("Void"), [], DeclarationFragments.Public) { DeclaringType = root, Body = boxes ? Using("stored") : HandBuiltModel.Block() };
        root.ConstructorsList.Add(chained);
        leaf.ConstructorsList.Add(new Constructor("Leaf", fragment.Built.Type("Void"), [], DeclarationFragments.Public)
        {
            DeclaringType = leaf,
            DeclarationNode = HandBuiltModel.Node(37),
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = chained,
            Body = HandBuiltModel.Block(),
        });

        AssertRefused(HandBuiltModel.Block(), boxes);
    }

    private Block Using(string use)
    {
        var node = HandBuiltModel.Node();
        var tested = new TypeTestPattern(node, contract, use == "type test that binds" ? new LocalVariable("t", contract) : null);
        Pattern compound = use switch
        {
            "negated type test" => new NegatedPattern(node, root, tested),
            "type test beside a pattern" => new ConjunctionPattern(node, contract, [tested, new CatchAllPattern(node, contract, null)]),
            "type test with members" => new PropertyPattern(node, contract, [], typeTest: tested),
            _ => tested,
        };
        var called = new Method("Held", Integer, [], DeclarationFragments.Public with { IsStatic = use == "static group" }) { DeclaringType = root };

        return use switch
        {
            "stored" => Stored(contract),
            "optional" => Stored(new UnionType([contract, fragment.Built.Type("Void")])),
            "union" => Stored(new UnionType([contract, Integer])),
            "union with the base" => Stored(new UnionType([root, contract])),
            "unknown" => Stored(UnknownType.Instance),
            "base" => Stored(root),
            "tuple" => HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("s", new TupleType([contract, Integer])),
                new TupleLiteralExpression(node, [This, HandBuiltModel.Literal(Integer, 1)], [null, null], new TupleType([root, Integer])))),
            "cast" => HandBuiltModel.Block(LifetimeFragments.Run(new CastExpression(node, This, contract, [], contract))),
            "group" or "static group" => HandBuiltModel.Block(LifetimeFragments.Run(new FunctionReferenceExpression(node, null, called, new FunctionType([], Integer)))),
            "type test in a switch" => HandBuiltModel.Block(LifetimeFragments.Run(new SwitchExpression(node, This,
                [new SwitchArm(node, new TypeTestPattern(node, contract, null), null, HandBuiltModel.Literal(Integer, 1))], Integer))),
            _ => HandBuiltModel.Block(LifetimeFragments.Run(new IsPatternExpression(node, This, compound, fragment.Built.Type("Boolean")))),
        };
    }

    private Block Stored(IMistType type)
    {
        return HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("s", type), This));
    }

    private Method Inherit(string name, Block body)
    {
        return Member(root, name, body);
    }

    private Method Member(MemberType owner, string name, Block body)
    {
        var method = new Method(name, Integer, [], DeclarationFragments.Public)
        {
            DeclarationNode = HandBuiltModel.Node(25),
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
            Body = body,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private StructType Structure(string name, bool isRef)
    {
        var type = new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsRef = isRef },
        };
        fragment.Types.Add(type);
        return type;
    }

    private Statement Call(Method method)
    {
        var node = HandBuiltModel.Node(37);
        return LifetimeFragments.Run(new InvocationExpression(node, new MemberAccessExpression(node, HandBuiltModel.Literal(leaf), method.Name, Integer), [], Integer, method, []));
    }

    private string Emitted()
    {
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(leaf, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());
        return writer.ToString();
    }

    private void AssertRefused(object body, bool refused, int at = 38)
    {
        var diagnostics = fragment.Built.Analyze(new RefStructPositionAnalyzer(), body, fragment.Types);

        Assert.Equal(refused ? [("MIST0250", at)] : [], diagnostics.Select(diagnostic => (diagnostic.Number.Value, diagnostic.Position().Start.Column)));
        Assert.All(diagnostics, diagnostic => Assert.Contains("'Leaf' cannot be converted to ", diagnostic.Message, StringComparison.Ordinal));
    }
}