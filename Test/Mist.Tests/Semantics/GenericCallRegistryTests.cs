using System.Reflection;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class GenericCallRegistryTests
{
    private readonly IMistType text = HandBuiltModel.Class("Text");
    private readonly GenericCallRegistry registry = new();

    [Fact]
    public void CallsAreGroupedByMethodAndKeepTheirArgumentsAndRepeats()
    {
        var first = Generic("Same");
        var second = Generic("Same");
        IMistType[] open = [Assert.Single(second.TypeParametersList)];
        IMistType[] closed = [text];
        IMistType[] equal = [text];

        registry.Record(second, open);
        registry.Record(first, closed);
        registry.Record(second, equal);
        registry.Record(second, open);

        AssertCalls(registry, (second, open), (second, equal), (second, open), (first, closed));
        Assert.Empty(registry.OfBlocks());
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    public void AUseWithoutTypeParametersOfItsOwnIsKeptOnlyForAGenericBlock(int? blockParameters, int kept)
    {
        var block = blockParameters is { } count ? Block(count) : null;
        var method = Plain("Read", block);
        var read = Read(block);

        for(var i = 0; i < 2; i++)
        {
            registry.Record(method, []);
            registry.Record(read);
        }

        Assert.Equal(Enumerable.Repeat(method, kept), registry.OfBlocks());
        Assert.Equal(Enumerable.Repeat(read, kept), registry.Reads());
        Assert.Empty(registry.All());
    }

    [Fact]
    public void AGenericMethodOfAGenericBlockIsACallAndNotABlockCall()
    {
        var method = Generic("Map", Block(1));
        IMistType[] arguments = [text];

        registry.Record(method, arguments);

        AssertCalls(registry, (method, arguments));
        Assert.Empty(registry.OfBlocks());
    }

    [Fact]
    public void AViewTakenEarlierShowsWhatIsRecordedLater()
    {
        var calls = registry.All();
        var blockCalls = registry.OfBlocks();
        var reads = registry.Reads();
        var block = Block(1);
        var method = Plain("Read", block);
        var read = Read(block);

        registry.Record(Generic("Map"), [text]);
        registry.Record(method, []);
        registry.Record(read);

        _ = Assert.Single(calls);
        Assert.Same(method, Assert.Single(blockCalls));
        Assert.Same(read, Assert.Single(reads));
        Assert.Equal((1, 1), (blockCalls.Count, reads.Count));
        Assert.Equal((method, read), (blockCalls[0], reads[0]));
    }

    [Fact]
    public void AnAbsorbedTrialFollowsItsParentAndNeitherSeesTheOthersLaterCalls()
    {
        var shared = Generic("Shared");
        var tried = Generic("Tried");
        var block = Block(1);
        var (before, during) = (Plain("Before", block), Plain("During", block));
        var (readBefore, readDuring) = (Read(block), Read(block));
        IMistType[] a = [text], b = [text], c = [text];
        var trial = new GenericCallRegistry();
        registry.Record(shared, a);
        registry.Record(before, []);
        registry.Record(readBefore);
        trial.Record(tried, b);
        trial.Record(shared, c);
        trial.Record(during, []);
        trial.Record(readDuring);

        AssertCalls(registry, (shared, a));
        registry.Absorb(trial);
        trial.Record(tried, a);
        registry.Record(tried, c);

        AssertCalls(registry, (shared, a), (shared, c), (tried, b), (tried, c));
        AssertCalls(trial, (tried, b), (tried, a), (shared, c));
        Assert.Equal([before, during], registry.OfBlocks());
        Assert.Equal([readBefore, readDuring], registry.Reads());
        Assert.Equal([during], trial.OfBlocks());
        Assert.Equal([readDuring], trial.Reads());
    }

    [Fact]
    public void TheSelectedTargetHoldsTheRules()
    {
        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All([typeof(GenericCallLog), typeof(VariadicUseLog)], type => Assert.Equal(target, type.Assembly.GetName().Name));
    }

    private static void AssertCalls(GenericCallRegistry registry, params (Method Method, IReadOnlyList<IMistType> Arguments)[] expected)
    {
        var recorded = registry.All().ToList();
        Assert.Equal(expected.Length, recorded.Count);
        Assert.All(expected, (call, i) =>
        {
            Assert.Same(call.Method, recorded[i].Method);
            Assert.Same(call.Arguments, recorded[i].TypeArguments);
        });
    }

    private Method Plain(string name, ExtensionBlock? block = null)
    {
        return new Method(name, text, [], DeclarationFragments.Public) { Scope = new Scope(null), DeclaringBlock = block };
    }

    private Method Generic(string name, ExtensionBlock? block = null)
    {
        var method = Plain(name, block);
        _ = BindingFragments.Parameter(method, "T");
        return method;
    }

    private static ExtensionBlock Block(int parameters)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null);
        block.TypeParametersList.AddRange(Enumerable.Range(0, parameters).Select(i => new TypeParameter($"T{i}", i, block.Scope, null)));
        return block;
    }

    private ExtensionPropertyAccessExpression Read(ExtensionBlock? block)
    {
        var property = new Property("Size", text, DeclarationFragments.Public);
        return new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(text), property, "Carrier", text) { Block = block };
    }
}