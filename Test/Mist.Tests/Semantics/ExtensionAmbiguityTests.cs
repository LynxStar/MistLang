using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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
    public void ARivalPairAfterTheFirstTiedCandidateIsRefused()
    {
        var wide = f.Binding.Built.Type("Int64");
        var (one, two) = (f.Block("One", dog, "one"), f.Block("Two", dog, "two"));
        Method[] tied = [f.Method(one, "F", f.Int, wide), f.Method(one, "F", wide, f.Int), f.Method(two, "F", wide, f.Int)];

        var choice = Select(tied, f.Int, f.Int);

        Assert.Null(choice.Selected);
        Assert.Equal(tied, choice.Ambiguous);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AConstraintSettlesARivalOnlyWhereTheArgumentBreaksIt(bool constrainedFirst, bool satisfied)
    {
        var animal = HandBuiltModel.Class("Animal");
        dog.BaseType = animal;
        var constrained = Generic(f.Block("One", dog, "one"), new TypeConstraint(animal));
        var free = Generic(f.Block("Two", dog, "two"));
        Method[] tied = constrainedFirst ? [constrained, free] : [free, constrained];

        var choice = Select(tied, satisfied ? dog : HandBuiltModel.Class("Rock"));

        Assert.Same(satisfied ? null : free, choice.Selected);
        Assert.Equal(satisfied ? tied : [], choice.Ambiguous);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("One", "One", "(A.Cat | string), (B.Cat | string)")]
    [InlineData("One", "Two", "One.F(A.Cat | string), Two.F(B.Cat | string)")]
    public void ATieBetweenTypesThatShareOnlyASimpleNameIsRefusedAndSpelledInFull(string first, string second, string spelled)
    {
        Method[] tied = [Taking(first, "A"), Taking(second, "B")];
        var diagnostics = new DiagnosticBag();

        var choice = Select(tied, f.Text);
        OverloadFailure.Report(choice, tied, [], "method 'F'", HandBuiltModel.Node(), diagnostics);

        Assert.Null(choice.Selected);
        Assert.Equal(tied, choice.Ambiguous);
        var reported = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0386", reported.Number.Value);
        Assert.Contains(spelled, reported.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATieBetweenSignaturesOfOneSpellingAndOneDeclarationIsBound()
    {
        Method[] tied = [Taking("One", "A"), Taking("One", "A")];

        Assert.Same(tied[0], Select(tied, f.Text).Selected);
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
    public void TheEnclosingNamespaceAnswersBeforeAnImportedOneOfOtherConstraints()
    {
        Import("One");
        _ = Generic(f.Block("One", dog, "one"));
        var expected = Generic(f.Block("App", dog, "app"), new TypeConstraint(dog));
        var callSite = new BodyScope(new NamespaceScope(f.Binding.Types, "App", f.Binding.Built.Model));

        Assert.Same(expected, Assert.Single(Assert.IsType<MethodGroupResult>(Find("F", callSite)).Methods));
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

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("One", "Two")]
    [InlineData("Two", "One")]
    public void ABareParameterAndAWiderReceiverAreNoTie(string first, string second)
    {
        Import(first, second);
        var animal = HandBuiltModel.Class("Animal");
        dog.BaseType = animal;
        var item = new TypeParameter("T", 0, new Scope(null), null);
        var blocks = new[] { f.Block("One", item, "one", item), f.Block("Two", animal, "two") };
        foreach(var block in blocks)
        {
            _ = f.Method(block, "Named");
        }

        var methods = Assert.IsType<MethodGroupResult>(Find("Named", f.Binding.Scope)).Methods;

        Assert.Equal(first, Select(methods).Selected?.DeclaringBlock?.NamespaceName);
        Assert.Equal(first, Converted(methods, out _)?.Method.DeclaringBlock?.NamespaceName);
        Assert.Equal(first, Assert.IsType<ExtensionPropertyResult>(Find("Tag", f.Binding.Scope)).Block.NamespaceName);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMethodGroupOfTwoImportedNamespacesIsAmbiguous()
    {
        Import("One", "Two");
        _ = f.Method(f.Block("One", dog, "one"), "Named");
        _ = f.Method(f.Block("Two", dog, "two"), "Named");

        _ = Converted(Assert.IsType<MethodGroupResult>(Find("Named", f.Binding.Scope)).Methods, out var ambiguous);

        Assert.True(ambiguous);
    }

    private FunctionReferenceExpression? Converted(IReadOnlyList<Method> methods, out bool ambiguous)
    {
        var group = new MethodGroupExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(dog), "Named", methods, null);
        return MethodGroupConversion.Convert(group, f.Binding.Built.Interner.GetOrCreateFunctionType([], f.Text), f.Binding.Built.Interner, out ambiguous) as FunctionReferenceExpression;
    }

    private Method Taking(string blockNamespace, string catNamespace)
    {
        var cat = new ClassType("Cat", catNamespace, new Scope(null), null, null);
        return f.Method(f.Block(blockNamespace, dog, blockNamespace), "F", f.Binding.Built.Interner.GetOrCreateUnionType([cat, f.Text]));
    }

    private Method Generic(ExtensionBlock block, params TypeParameterConstraint[] constraints)
    {
        var item = new TypeParameter("T", 0, new Scope(null), null);
        item.ConstraintsList.AddRange(constraints);
        var method = f.Method(block, "F", item);
        method.TypeParametersList.Add(item);
        return method;
    }

    private OverloadChoice<Method> Select(IReadOnlyList<Method> candidates, params IMistType[] arguments)
    {
        return OverloadResolution.Select(candidates, [.. arguments.Select(type => HandBuiltModel.Literal(type))], null, null, f.Binding.Built.Interner);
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