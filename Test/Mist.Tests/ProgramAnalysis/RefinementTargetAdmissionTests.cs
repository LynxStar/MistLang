using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefinementTargetAdmissionTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("declaration")]
    [InlineData("assignment")]
    [InlineData("union declaration")]
    [InlineData("named argument")]
    [InlineData("where argument")]
    [InlineData("symbolic where argument")]
    [InlineData("parameter reassignment")]
    [InlineData("return")]
    [InlineData("construction")]
    [InlineData("chain")]
    [InlineData("index")]
    [InlineData("symbolic index")]
    public void AnIncompatibleBaseConversionOwesNoRefinementProof(string site)
    {
        var octet = h.Built.Type("Byte");
        var small = h.Refine(octet, ComparisonKind.LessThanOrEqual, 10L, "Small");
        var where = h.Refine(octet, ComparisonKind.LessThanOrEqual, 10L, null);
        var bad = h.Literal(300L);
        var place = Local(where, "slot");
        var owner = HandBuiltModel.Class("Crate");
        var constructor = new Constructor(owner.Name, owner, [new Parameter("item", small)], new MemberModifiers()) { DeclaringType = owner };

        object root = site switch
        {
            "declaration" => Need(h.Literal(5L, h.Built.Type("Int64")), h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L)),
            "assignment" => HandBuiltModel.Block(Need(h.Literal(10L), small), Evaluate(Assign(Local(small), bad))),
            "union declaration" => Need(bad, new UnionType([small, h.String])),
            "named argument" => h.Call(bad, small),
            "where argument" => h.Call(bad, where),
            "symbolic where argument" => h.Call(Local(h.Int), where),
            "parameter reassignment" => Evaluate(Assign(place, bad)),
            "return" => new ReturnStatement(bad, small),
            "construction" => new NewExpression(HandBuiltModel.Node(), owner, [bad], constructor, [], [small]),
            "chain" => Chain(owner, constructor, bad, small),
            "index" => Index(owner, bad, where),
            "symbolic index" => Index(owner, Local(h.Int), where),
            _ => throw new InvalidOperationException(site),
        };

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), root, [owner]));
    }

    [Fact]
    public void ACharRefinementDoesNotRejudgeAnIntThatCannotConvertToChar()
    {
        var upper = h.Between(h.Built.Type("Char"), 'A', 'Z');
        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), Need(h.Literal(5L), upper)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectedConstructorOrChainCanDischargeItsArgumentContract(bool chain)
    {
        var owner = HandBuiltModel.Class("Crate");
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, null);
        var constructor = new Constructor(owner.Name, owner, [new Parameter("size", positive)], new MemberModifiers()) { DeclaringType = owner };
        var argument = h.Literal(3L);
        var root = chain ? (object)Chain(owner, constructor, argument, positive)
            : new NewExpression(HandBuiltModel.Node(), owner, [argument], constructor, [], [positive]);

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), root, [owner]));
    }

    [Theory]
    [InlineData("Int32", false)]
    [InlineData("Int64", false)]
    [InlineData("Int32", true)]
    [InlineData("String", true)]
    public void AClosedWhereUsesItsNewBaseButKeepsItsDeclarationEvidence(string baseName, bool declarationFailed)
    {
        var type = h.Built.Type(baseName);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var allowed = new NegatedPattern(HandBuiltModel.Node(), parameter,
            h.Compare(parameter, ComparisonKind.Equal, 18L));
        var declared = new RefinedType(parameter, HandBuiltModel.Node())
        {
            Predicate = declarationFailed ? h.Compare(parameter, ComparisonKind.GreaterThanOrEqual, 18L) : allowed,
        };
        var closed = declared.Close(type, new Dictionary<TypeParameter, IMistType> { [parameter] = type });
        var accepted = h.Literal(baseName == "String" ? "x" : 3L, type);
        var rule = new RefinementAnalyzer();

        Assert.Empty(h.Built.Analyze(rule, h.Call(accepted, closed)));
        if(!declarationFailed)
        {
            Assert.Equal("MIST0276", Assert.Single(h.Built.Analyze(rule, h.Call(h.Literal(18L, type), closed))).Number.Value);
        }
    }

    [Fact]
    public void AValueAlreadyOfAnOpaqueRefinementNeedsNoReinterpretation()
    {
        var box = HandBuiltModel.Class("Box");
        var petite = RefinePattern(box, new PropertyPattern(HandBuiltModel.Node(), box, []), "Petite");
        var binding = Local(petite, "small");
        var test = new IsPatternExpression(HandBuiltModel.Node(), Local(box), new TypeTestPattern(HandBuiltModel.Node(),
            petite, binding.Local, refinement: petite.Predicate), h.Bool);
        var codes = new UnionType([h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L), h.Regex("x")]);
        var body = HandBuiltModel.Block(If(test, Need(binding, petite)), Evaluate(h.Call(binding, petite)),
            new ReturnStatement(binding, petite));

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), Need(h.Literal(5L), codes)));
    }

    private IndexExpression Index(ConcreteType owner, Expression value, IMistType target)
    {
        var indexer = new Indexer(h.Int, [new Parameter("slot", target)], new MemberModifiers()) { DeclaringType = owner };
        return new IndexExpression(HandBuiltModel.Node(), Local(owner), value, h.Int) { Indexer = indexer, ParameterType = target };
    }

    private static Block Chain(ConcreteType owner, Constructor called, Expression value, IMistType target)
    {
        var body = HandBuiltModel.Block();
        var chain = new Constructor(owner.Name, owner, [], new MemberModifiers())
        {
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = called,
            DeclarationNode = HandBuiltModel.Node(),
            DeclaringType = owner,
            Body = body,
            ChainParameterTypes = [target],
        };
        chain.ChainArgumentsList.Add(value);
        owner.ConstructorsList.Add(chain);
        return body;
    }
}