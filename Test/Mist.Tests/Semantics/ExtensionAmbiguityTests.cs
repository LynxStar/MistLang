using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ExtensionAmbiguityTests
{
    private readonly ExtensionFragments f = new();
    private readonly ClassType dog = HandBuiltModel.Class("Dog");

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("One", "Two", true)]
    [InlineData("One", "One", false)]
    public void ATieBetweenEqualSignaturesIsRefusedOnlyAcrossNamespaces(string first, string second, bool refused)
    {
        Method[] tied = [f.Method(f.Block(first, dog, "first"), "Named", f.Int), f.Method(f.Block(second, dog, "second"), "Named", f.Int)];

        var choice = OverloadResolution.Select(tied, [HandBuiltModel.Literal(f.Int)], null, null, f.Binding.Built.Interner);

        Assert.Same(refused ? null : tied[0], choice.Selected);
        Assert.Equal(refused ? tied : [], choice.Ambiguous);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATiedProjectedExtensionIsARival()
    {
        var declared = f.Method(f.Block("One", dog, "declared"), "Named");
        var projected = new Method("Named", f.Text, [], DeclarationFragments.Public) { ProjectedBlock = f.Block("Two", dog, "projected") };

        var choice = OverloadResolution.Select([declared, projected], [], null, null, f.Binding.Built.Interner);

        Assert.Equal([declared, projected], choice.Ambiguous);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("One", "Two")]
    [InlineData("Two", "One")]
    public void APropertyOfTwoImportedNamespacesIsAmbiguous(string first, string second)
    {
        Import(first, second);
        _ = f.Block("One", dog, "one");
        _ = f.Block("Two", dog, "two");

        var candidates = Assert.IsType<AmbiguousResult>(Find("Tag", f.Binding.Scope)).Candidates;

        Assert.Equal([first, second], candidates.Select(candidate => Assert.IsType<ExtensionPropertyResult>(candidate).Block.NamespaceName));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnimportedNamespaceDoesNotMakeAPropertyAmbiguous()
    {
        Import("One");
        var one = f.Block("One", dog, "one");
        _ = f.Block("Two", dog, "two");

        Assert.Same(one, Assert.IsType<ExtensionPropertyResult>(Find("Tag", f.Binding.Scope)).Block);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheEnclosingNamespaceAnswersBeforeAnImportedOne()
    {
        Import("One");
        var imported = f.Block("One", dog, "one");
        var enclosing = f.Block("App", dog, "app");
        _ = f.Method(imported, "Named");
        var expected = f.Method(enclosing, "Named");
        var callSite = new BodyScope(new NamespaceScope(f.Binding.Types, "App", f.Binding.Built.Model));

        Assert.Same(enclosing, Assert.IsType<ExtensionPropertyResult>(Find("Tag", callSite)).Block);
        Assert.Same(expected, Assert.Single(Assert.IsType<MethodGroupResult>(Find("Named", callSite)).Methods));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMoreSpecificReceiverSettlesTwoImportedNamespaces()
    {
        Import("One", "Two");
        var animal = HandBuiltModel.Class("Animal");
        dog.BaseType = animal;
        _ = f.Block("One", animal, "one");
        var two = f.Block("Two", dog, "two");

        Assert.Same(two, Assert.IsType<ExtensionPropertyResult>(Find("Tag", f.Binding.Scope)).Block);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMethodGroupOfTwoImportedNamespacesIsAmbiguous()
    {
        Import("One", "Two");
        _ = f.Method(f.Block("One", dog, "one"), "Named");
        _ = f.Method(f.Block("Two", dog, "two"), "Named");
        var methods = Assert.IsType<MethodGroupResult>(Find("Named", f.Binding.Scope)).Methods;
        var group = new MethodGroupExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(dog), "Named", methods, null);

        _ = MethodGroupConversion.Convert(group, f.Binding.Built.Interner.GetOrCreateFunctionType([], f.Text), f.Binding.Built.Interner, out var ambiguous);

        Assert.True(ambiguous);
    }

    private void Import(params string[] namespaces)
    {
        foreach(var name in namespaces)
        {
            f.Binding.Types.DeclareImport(name);
        }
    }

    private LookupResult Find(string name, Scope callSite)
    {
        return ExtensionLookup.Find(dog, name, MemberVisibility.InstanceOnly, callSite, allowProperties: true, f.Binding.Built.Model);
    }
}