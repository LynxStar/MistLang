using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class MemberUseTests
{
    private readonly IMistType integer = new HandBuiltModel().Type("Int32");
    private readonly IMistType boolean = new HandBuiltModel().Type("Boolean");
    private readonly StructType structure = Struct("Q");

    [Theory]
    [InlineData("call")]
    [InlineData("function reference")]
    [InlineData("property read")]
    [InlineData("extension property read")]
    [InlineData("element read")]
    [InlineData("pattern")]
    [InlineData("switch pattern")]
    public void EverySyntaxThatRunsAMemberNamesTheMemberAndTheValueItRunsOn(string syntax)
    {
        var receiver = new LocalReferenceExpression(Node(), new LocalVariable("held", structure));
        var method = new Method("Run", integer, [], default) { DeclaringType = structure };
        var property = new Property("Next", integer, default) { DeclaringType = structure, Getter = new PropertyAccessor() };
        var indexer = new Indexer(integer, [new Parameter("at", integer)], default) { DeclaringType = structure };
        var tested = new PropertyPattern(Node(), structure,
            [new PropertySubpattern(Node(), property.Name, new ComparisonPattern(Node(), integer, ComparisonKind.Equal, Literal(integer, 1)), integer, new PropertyResult(property, structure, []))]);

        (Expression Node, object Member) use = syntax switch
        {
            "call" => (new InvocationExpression(Node(), Member(receiver, method.Name, new MethodGroupResult([method])), [], integer, method, []), method),
            "function reference" => (new FunctionReferenceExpression(Node(), receiver, method, integer), method),
            "property read" => (Member(receiver, property.Name, new PropertyResult(property, structure, [])), property),
            "extension property read" => (new ExtensionPropertyAccessExpression(Node(), receiver, property, "Carrier", integer), property),
            "element read" => (new IndexExpression(Node(), receiver, Literal(integer, 0), integer) { Indexer = indexer }, indexer),
            "pattern" => (new IsPatternExpression(Node(), receiver, tested, boolean), property),
            _ => (new SwitchExpression(Node(), receiver, [new SwitchArm(Node(), tested, null, Literal(integer, 1))], integer), property),
        };

        var found = Assert.Single(ReceiverWrites.Uses(use.Node));
        Assert.Same(receiver, found.Receiver);
        Assert.Same(use.Member, found.Member);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AMemberNamedWithoutAReceiverRunsOnTheEnclosingValueUnlessItIsStatic(bool isStatic, bool runs)
    {
        var modifiers = new MemberModifiers { IsStatic = isStatic };
        var method = new Method("Run", integer, [], modifiers) { DeclaringType = structure };
        var property = new Property("Next", integer, modifiers) { DeclaringType = structure };
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [], integer, method, []);
        var read = new PropertyReferenceExpression(Node(), property);

        Assert.Equal(runs ? [new MemberUse(null, method)] : [], ReceiverWrites.Uses(call));
        Assert.Equal(runs ? [new MemberUse(null, property)] : [], ReceiverWrites.Uses(read));
    }

    [Fact]
    public void AFieldReadRunsNoMember()
    {
        var field = new Field("n", integer, default, default) { DeclaringType = structure };
        var receiver = new LocalReferenceExpression(Node(), new LocalVariable("held", structure));

        Assert.Empty(ReceiverWrites.Uses(Member(receiver, field.Name, new FieldResult(field, structure, []))));
        Assert.Empty(ReceiverWrites.Uses(receiver));
    }

    private MemberAccessExpression Member(Expression receiver, string name, LookupResult member)
    {
        return new MemberAccessExpression(Node(), receiver, name, integer, member: member);
    }

    [Theory]
    [InlineData("method", "nothing proved", false)]
    [InlineData("method", "proved readonly", true)]
    [InlineData("method", "takes this frozen", true)]
    [InlineData("method", "takes this borrowed", false)]
    [InlineData("method", "declared readonly", true)]
    [InlineData("property", "nothing proved", false)]
    [InlineData("property", "proved readonly", true)]
    [InlineData("property", "takes this frozen", true)]
    [InlineData("property", "declared readonly", true)]
    [InlineData("indexer", "nothing proved", false)]
    [InlineData("indexer", "proved readonly", true)]
    [InlineData("indexer", "declared readonly", true)]
    public void WhatFlowProvedOfAMemberSaysWhetherItKeepsItsReceiverWhateverKindOfMemberItIs(string kind, string proof, bool keeps)
    {
        var declared = new MemberModifiers { IsReadonly = proof == "declared readonly" };
        var method = new Method("Run", integer, [], declared) { DeclaringType = structure };
        var property = new Property("Next", integer, declared) { DeclaringType = structure, Getter = new PropertyAccessor() };
        var indexer = new Indexer(integer, [new Parameter("at", integer)], declared) { DeclaringType = structure };
        var signature = proof switch
        {
            "proved readonly" => MemberSignature.Nothing with { Readonly = true },
            "takes this frozen" => MemberSignature.Nothing with { Level = ThisTier.Frozen },
            "takes this borrowed" => MemberSignature.Nothing with { Level = ThisTier.Borrowed },
            _ => MemberSignature.Nothing,
        };
        var known = new Signatures(new Dictionary<object, MemberSignature> { [method] = signature },
            new Dictionary<object, MemberSignature> { [property] = signature, [indexer] = signature }, new Dictionary<object, MemberSignature>());

        Assert.Equal(keeps, ReceiverWrites.Keeps(kind switch { "method" => method, "property" => property, _ => indexer }, known));
    }

    [Fact]
    public void AMemberOfAReadonlyStructKeepsItsReceiverWithNothingProved()
    {
        var frozen = new StructType("R", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsReadonly = true } };
        var property = new Property("Next", integer, default) { DeclaringType = frozen, Getter = new PropertyAccessor() };

        Assert.True(ReceiverWrites.Keeps(property, Signatures.Empty));
        Assert.False(ReceiverWrites.Keeps(new Field("Count", integer, OwnershipKind.Unrestricted, default), Signatures.Empty));
    }
}