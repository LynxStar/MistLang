using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ConstructorDeclarationDecisionTests
{
    [Fact]
    public void TheSelectedAssemblySuppliesTheBuildersDecisions()
    {
        var target = typeof(ConstructorDeclarationDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(
            [typeof(ConstructorDeclaration), typeof(IConstructorSteps), typeof(WrittenChain)],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
        Assert.Contains(
            typeof(ConstructorBuilder).GetNestedTypes(BindingFlags.NonPublic), type => type.GetInterfaces().Contains(typeof(IConstructorSteps)));
    }

    [Theory]
    [InlineData(false, false, false, new string[0])]
    [InlineData(true, true, false, new[] { "refuse Async" })]
    [InlineData(false, false, true, new[] { "refuse ReceiverTier" })]
    [InlineData(true, false, true, new[] { "refuse Async", "refuse ReceiverTier" })]
    public void EachRefusalIsIndependentAndNoneStopsPublication(bool isAsync, bool isStatic, bool hasTier, string[] refusals)
    {
        var steps = new Recorder(new MemberModifiers { IsAsync = isAsync, IsStatic = isStatic }, hasTier ? default(ThisTier) : null);

        ConstructorDeclaration.Declare(new ConstructorDeclarationNode(), steps);

        Assert.Equal(["signature", $"static {isStatic}", "constraints", .. refusals, "create None", "attributes", "publish"], steps.Log);
    }

    [Theory]
    [InlineData(": this()", ConstructorChainKind.This, false)]
    [InlineData(": this(1)", ConstructorChainKind.This, true)]
    [InlineData(": base()", ConstructorChainKind.Base, false)]
    [InlineData(": base(1)", ConstructorChainKind.Base, true)]
    public void AWrittenChainKeepsItsNodeAndItsArguments(string text, ConstructorChainKind kind, bool hasArguments)
    {
        var node = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseConstructorChain);

        var chain = WrittenChain.Read(node);

        Assert.Equal(kind, chain.Kind);
        Assert.Same(node, chain.Node);
        var written = node is ThisChainConstructorChainNode own ? own.Arguments : ((BaseChainConstructorChainNode)node).Arguments;
        Assert.Same(written, chain.Arguments);
        Assert.Equal(hasArguments, chain.Arguments is not null);
    }

    [Fact]
    public void AConstructorWithoutAChainHasNeitherNodeNorArguments()
    {
        var chain = WrittenChain.Read(null);

        Assert.Equal(ConstructorChainKind.None, chain.Kind);
        Assert.Null(chain.Node);
        Assert.Null(chain.Arguments);
    }

    private sealed class Recorder(MemberModifiers modifiers, ThisTier? tier) : IConstructorSteps
    {
        public List<string> Log { get; } = [];

        public ThisTier? DeclaredThisTier => tier;

        public MemberModifiers ResolveSignature()
        {
            Log.Add("signature");
            return modifiers;
        }

        public void SetStatic(bool isStatic)
        {
            Log.Add($"static {isStatic}");
        }

        public void ResolveConstraints()
        {
            Log.Add("constraints");
        }

        public void Refuse(ConstructorRefusal refusal)
        {
            Log.Add($"refuse {refusal}");
        }

        public void Create(WrittenChain chain)
        {
            Log.Add($"create {chain.Kind}");
        }

        public void BuildAttributes()
        {
            Log.Add("attributes");
        }

        public void Publish()
        {
            Log.Add("publish");
        }
    }
}