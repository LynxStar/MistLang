using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ExtensionOrderTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Lib", "lib", true)]
    [InlineData("Lib", "Lib", false)]
    [InlineData("", "Lib", true)]
    [InlineData(null, "Lib", false)]
    [InlineData("Lib", null, false)]
    public void OnlyDistinctDeclaredNamespacesCanCompete(string? first, string? second, bool expected)
    {
        static ExtensionBlock? block(string? name)
        {
            return name is null ? null : new ExtensionBlock("self", name, new Scope(null), null);
        }

        Assert.Equal(expected, ExtensionOrder.InDifferentNamespaces(block(first), block(second)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true, true, 1)]
    [InlineData(true, false, false, 1)]
    [InlineData(false, true, false, 0)]
    public void OnlyAStrictlyNarrowerReceiverNeedsAdmission(bool narrower, bool admitted, bool wins, int checks)
    {
        var site = new ReceiverPair(narrower, admitted);

        Assert.Equal(wins, new ExtensionOrder(site).Beats(0, 1));
        Assert.Equal(checks, site.Checks);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void FallbackKeepsDistinctSignaturesInOrderAndDropsThoseHiddenAtEitherLevel()
    {
        var f = new ExtensionFragments();
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var puppy = HandBuiltModel.Class("Puppy", dog);
        var root = f.Block("", animal, "root");
        var middle = f.Block("", dog, "middle");
        var leaf = f.Block("", puppy, "leaf");
        _ = f.Method(root, "Put", f.Int);
        var pair = f.Method(root, "Put", f.Int, f.Text);
        var number = f.Method(middle, "Put", f.Int);
        _ = f.Method(middle, "Put", f.Text);
        var text = f.Method(leaf, "Put", f.Text);

        var group = Assert.IsType<MethodGroupResult>(
            ExtensionLookup.Find(puppy, "Put", MemberVisibility.InstanceOnly, f.Binding.Scope, true, f.Binding.Built.Model));

        Assert.Same(text, Assert.Single(group.Methods));
        Assert.Equal([pair, number], group.LessSpecific);
    }

    private sealed class ReceiverPair(bool narrower, bool admitted) : IExtensionSite
    {
        private readonly ExtensionBlock[] blocks =
        [
            new("self", "A", new Scope(null), null) { ResolvedReceiverType = HandBuiltModel.Class("A") },
            new("self", "B", new Scope(null), null) { ResolvedReceiverType = HandBuiltModel.Class("B") },
        ];

        public int Count => blocks.Length;

        public int Checks { get; private set; }

        public IExtensionBlock Block(int index)
        {
            return blocks[index];
        }

        public IMistType? Pattern(int index)
        {
            return blocks[index].ResolvedReceiverType;
        }

        public IMistType Close(int index, IMistType pattern)
        {
            return pattern;
        }

        public bool IsWithin(IMistType source, IMistType target)
        {
            return narrower && ReferenceEquals(source, Pattern(0));
        }

        public IMistType? Unsized(IMistType written)
        {
            return null;
        }

        public bool Admits(int index)
        {
            Assert.Equal(0, index);
            Checks++;
            return admitted;
        }

        public IMistType? Instantiate(int index, IMistType pattern)
        {
            throw new NotSupportedException();
        }

        public bool IsUnknown(IMistType written)
        {
            throw new NotSupportedException();
        }

        public bool IsNarrower(IMistType source, IMistType target)
        {
            throw new NotSupportedException();
        }

        public bool IsIdentity(IMistType left, IMistType right)
        {
            throw new NotSupportedException();
        }

        public bool SameParameters(int left, int right)
        {
            throw new NotSupportedException();
        }

        public bool SameConditions(int left, int right)
        {
            throw new NotSupportedException();
        }

        public bool IsUnconditional(int index)
        {
            throw new NotSupportedException();
        }

        public bool Encloses(int index)
        {
            throw new NotSupportedException();
        }

        public int FirstPosition(int index)
        {
            throw new NotSupportedException();
        }

        public bool IsFallback(int index)
        {
            throw new NotSupportedException();
        }
    }
}