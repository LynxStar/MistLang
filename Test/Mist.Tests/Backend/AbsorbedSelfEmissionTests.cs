using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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