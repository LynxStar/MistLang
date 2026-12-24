using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>A body a struct absorbs still means the base by <c>this</c> (struct-inheritance Requirement 4).</summary>
[Trait("Tier", "2")]
public sealed class AbsorbedSelfEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType root = HandBuiltModel.Struct("Root");

    private MistType Integer => model.Type("Int32");

    private ThisExpression This => new(HandBuiltModel.Node(), root);

    [Theory]
    [InlineData("union", false, "return ((Root)this);")]
    [InlineData("union", true, "return ((Root)this);")]
    [InlineData("optional", true, "return this;")]
    [InlineData("base", true, "return this;")]
    [InlineData("tuple", true, "return (((Root)this), 1);")]
    [InlineData("tuple", false, "return (this, 1);")]
    [InlineData("tuple of an optional", true, "return (((Root)this), 1);")]
    [InlineData("tuple of an abstract", true, "return (this, 1);")]
    public void ThisIsConvertedToItsBaseWhereCSharpWouldNotReachIt(string use, bool isRef, string expected)
    {
        var contract = new AbstractType("IThing", "Probe", null, null, null);
        root.BaseAbstractTypes.Add(contract);
        var optional = model.Interner.GetOrCreateUnionType([root, model.Type("Void")]);
        var target = use switch
        {
            "union" => model.Interner.GetOrCreateUnionType([root, Integer]),
            "optional" => optional,
            "base" => root,
            "tuple" => new TupleType([root, Integer]),
            "tuple of an optional" => new TupleType([optional, Integer]),
            _ => new TupleType([contract, Integer]),
        };
        Expression value = use.StartsWith("tuple", StringComparison.Ordinal)
            ? new TupleLiteralExpression(HandBuiltModel.Node(), [This, HandBuiltModel.Literal(Integer, 1)], [null, null], new TupleType([root, Integer]))
            : This;

        Assert.Contains(expected, Absorbed(value, target, isRef), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bound", false, "((Root)this) is Root r")]
    [InlineData("bound", true, "((Root)this) is Root r")]
    [InlineData("bare", true, "this is Root;")]
    [InlineData("typed members", true, "((Root)this) is Root { }")]
    [InlineData("switch", false, "((Root)this) switch")]
    [InlineData("switch", true, "((Root)this) switch")]
    [InlineData("switch naming an abstract", true, "return this switch")]
    [InlineData("catch-all", true, "return this switch")]
    public void ThisIsMatchedAsItsBaseWhereThePatternNamesTheBase(string pattern, bool isRef, string expected)
    {
        var contract = new AbstractType("IThing", "Probe", null, null, null);
        root.BaseAbstractTypes.Add(contract);
        var bound = Test(root, "r");
        Expression value = pattern switch
        {
            "bound" => Is(bound),
            "bare" => Is(new TypeTestPattern(HandBuiltModel.Node(), root, null)),
            "typed members" => Is(new PropertyPattern(HandBuiltModel.Node(), root, [], new LocalVariable("p", root), new TypeTestPattern(HandBuiltModel.Node(), root, null))),
            "switch" => Choice(bound),
            "switch naming an abstract" => Choice(Test(contract, "a"), bound),
            _ => Choice(new CatchAllPattern(HandBuiltModel.Node(), root, new LocalVariable("v", root))),
        };

        Assert.Contains(expected, Absorbed(value, value.Type, isRef), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAccessorTheStructAbsorbsMatchesItsBaseToo()
    {
        var accessor = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(Choice(Test(root, "r")), Integer)) };
        root.PropertiesList.Add(new Property("Seen", Integer, DeclarationFragments.Public) { DeclaringType = root, Getter = accessor });

        Assert.Contains("((Root)this) switch", Leaf(isRef: true), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, "return MistInvariant.Text(((Root)this));")]
    [InlineData(false, false, "return MistInvariant.Text(this);")]
    [InlineData(true, true, "return MistInvariant.Text(this);")]
    public void AnObjectMemberIsCalledOnTheBaseWhereTheRefStructHasNone(bool isRef, bool hasOwn, string expected)
    {
        var node = HandBuiltModel.Node();
        var universal = new Method("ToString", model.Type("String"), [], DeclarationFragments.Public)
        {
            DeclaringBlock = new ExtensionBlock("self", "Standard", new Scope(null), null) { ResolvedReceiverType = UnknownType.Instance },
        };
        var call = new InvocationExpression(node, new MemberAccessExpression(node, This, "ToString", model.Type("String")), [], model.Type("String"), universal, []);
        if(hasOwn)
        {
            _ = DeclarationFragments.Method(root, "ToString", model.Type("String"));
        }

        Assert.Contains(expected, Absorbed(call, model.Type("String"), isRef), StringComparison.Ordinal);
    }

    private static TypeTestPattern Test(IMistType tested, string name)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), tested, new LocalVariable(name, tested));
    }

    private IsPatternExpression Is(Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), This, pattern, model.Type("Boolean"));
    }

    private SwitchExpression Choice(params Pattern[] patterns)
    {
        return new SwitchExpression(HandBuiltModel.Node(), This,
            [.. patterns.Select(pattern => new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltModel.Literal(Integer, 1)))], Integer);
    }

    private string Absorbed(Expression value, IMistType result, bool isRef)
    {
        root.MethodsList.Add(new Method("Read", result, [], DeclarationFragments.Public)
        {
            DeclaringType = root,
            Body = HandBuiltModel.Block(new ReturnStatement(value, result)),
        });

        return Leaf(isRef);
    }

    private string Leaf(bool isRef)
    {
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.Modifiers = new MemberModifiers { IsRef = isRef };
        leaf.BaseType = root;
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(leaf, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());

        return writer.ToString();
    }
}