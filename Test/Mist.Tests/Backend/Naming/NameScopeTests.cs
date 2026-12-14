using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Tests.Backend.Naming;

[Trait("Tier", "1")]
public sealed class NameScopeTests
{
    [Theory]
    [InlineData("app", new[] { "System" }, new string[0], "Func")]
    [InlineData("app", new string[0], new string[0], "System.Func")]
    [InlineData("app", new[] { "System" }, new[] { "Func" }, "System.Func")]
    [InlineData("app", new[] { "System" }, new[] { "Func", "System" }, "global::System.Func")]
    [InlineData("", new[] { "System" }, new[] { "System" }, "Func")]
    public void AnImportedTypeTakesTheShortestNameThatNothingHides(string enclosing, string[] usings, string[] hidden, string expected)
    {
        Assert.Equal(expected, Spell(new NamespaceIndex(), enclosing, usings, hidden, new TypeReference("System", "Func")));
    }

    [Theory]
    [InlineData("app", "W")]
    [InlineData("app.core", "W")]
    [InlineData("other", "app.W")]
    [InlineData("", "app.W")]
    public void ATypeInAnEnclosingNamespaceIsWrittenBare(string enclosing, string expected)
    {
        Assert.Equal(expected, Spell(new NamespaceIndex(), enclosing, [], [], new TypeReference("app", "W")));
    }

    [Fact]
    public void ALocalNamedLikeTheNamespaceLeavesTheBareTypeName()
    {
        Assert.Equal("W", Spell(new NamespaceIndex(), "", ["app"], ["app"], new TypeReference("app", "W")));
    }

    [Fact]
    public void TwoImportsOfOneSimpleNameKeepTheNamespace()
    {
        var index = new NamespaceIndex();
        index.DeclareType("Alpha", "Thing");
        index.DeclareType("Beta", "Thing");

        Assert.Equal("Alpha.Thing", Spell(index, "app", ["Alpha", "Beta", "System"], [], new TypeReference("Alpha", "Thing")));
    }

    [Theory]
    [InlineData("app", "Func")]
    [InlineData("", "Func")]
    public void ATypeInAnEnclosingNamespaceShadowsAnImport(string declaring, string name)
    {
        var index = new NamespaceIndex();
        index.DeclareType(declaring, name);

        Assert.Equal("System.Func", Spell(index, "app", ["System"], [], new TypeReference("System", "Func")));
    }

    [Fact]
    public void ANamespaceNamedLikeTheRootUnderTheFilesNamespaceNeedsTheGlobalAlias()
    {
        var index = new NamespaceIndex();
        index.DeclareNamespace("app.System");

        Assert.Equal("global::System.Func", Spell(index, "app", [], [], new TypeReference("System", "Func")));
    }

    [Theory]
    [InlineData("Fixture.Probes", new string[0], "Core.Widget")]
    [InlineData("Fixture.Probes", new[] { "Core" }, "Fixture.Core.Widget")]
    [InlineData("Probes", new string[0], "Fixture.Core.Widget")]
    [InlineData("Probes", new[] { "Fixture" }, "global::Fixture.Core.Widget")]
    public void AHiddenSegmentTakesTheNextLongerName(string enclosing, string[] hidden, string expected)
    {
        var index = new NamespaceIndex();
        index.DeclareType("Fixture.Core", "Widget");

        Assert.Equal(expected, Spell(index, enclosing, [], hidden, new TypeReference("Fixture.Core", "Widget")));
    }

    [Fact]
    public void ANamespaceTheFileIsInsideIsReachedFromItsChild()
    {
        Assert.Equal("Tasks.Task", Spell(new NamespaceIndex(), "System.Threading", [], [], new TypeReference("System.Threading.Tasks", "Task")));
    }

    [Fact]
    public void AUsingImportsTypesButNotChildNamespaces()
    {
        Assert.Equal("System.Threading.Tasks.Task", Spell(new NamespaceIndex(), "app", ["System"], [], new TypeReference("System.Threading.Tasks", "Task")));
    }

    [Theory]
    [InlineData(new string[0], "", "MistContext")]
    [InlineData(new[] { "MistContext" }, "", "global::MistContext")]
    [InlineData(new string[0], "app", "global::MistContext")]
    public void AGlobalTypeIsBareUnlessSomethingInScopeTakesItsName(string[] hidden, string shadowingNamespace, string expected)
    {
        var index = new NamespaceIndex();
        if(shadowingNamespace.Length > 0)
        {
            index.DeclareType(shadowingNamespace, "MistContext");
        }

        Assert.Equal(expected, Spell(index, "app", [], hidden, new TypeReference("", "MistContext")));
    }

    [Fact]
    public void KeywordSegmentsAreWrittenVerbatim()
    {
        Assert.Equal("@fixed.@event.@class", Spell(new NamespaceIndex(), "app", [], [], new TypeReference("fixed.event", "class")));
    }

    [Fact]
    public void BothImportsOfVoidLeaveStandardsVoidQualified()
    {
        var index = new NamespaceIndex();
        index.DeclareType("System", "Void");

        Assert.Equal("Standard.Void", Spell(index, "app", ["Standard", "System"], [], new TypeReference("Standard", "Void")));
        Assert.Equal("Void", Spell(index, "app", ["Standard"], [], new TypeReference("Standard", "Void")));
    }

    [Theory]
    [InlineData(new string[0], false, "System.Runtime.CompilerServices.CompilerGenerated")]
    [InlineData(new[] { "System.Runtime.CompilerServices" }, false, "CompilerGenerated")]
    [InlineData(new[] { "System.Runtime.CompilerServices" }, true, "CompilerGeneratedAttribute")]
    public void AnAttributeDropsItsSuffixOnlyWhereTheUnsuffixedNameBindsToNothing(string[] usings, bool unsuffixedTaken, string expected)
    {
        var index = new NamespaceIndex();
        index.DeclareType("System.Runtime.CompilerServices", "CompilerGeneratedAttribute");
        if(unsuffixedTaken)
        {
            index.DeclareType("System.Runtime.CompilerServices", "CompilerGenerated");
        }

        var reference = new TypeReference("System.Runtime.CompilerServices", "CompilerGenerated", AttributeForm.Short);

        Assert.Equal(expected, Spell(index, "app", usings, [], reference));
    }

    [Theory]
    [InlineData(false, "ObsoleteAttribute")]
    [InlineData(true, "@ObsoleteAttribute")]
    public void AnAttributeWrittenWithItsSuffixIsVerbatimWhenALongerNameCouldAnswer(bool suffixedTaken, string expected)
    {
        var index = new NamespaceIndex();
        if(suffixedTaken)
        {
            index.DeclareType("System", "ObsoleteAttributeAttribute");
        }

        var reference = new TypeReference("System", "ObsoleteAttribute", AttributeForm.Full);

        Assert.Equal(expected, Spell(index, "app", ["System"], [], reference));
    }

    private static string Spell(NamespaceIndex index, string enclosing, string[] usings, string[] hidden, TypeReference reference)
    {
        return new NameScope(index, enclosing, usings, hidden.ToHashSet(StringComparer.Ordinal)).Spell(reference);
    }
}