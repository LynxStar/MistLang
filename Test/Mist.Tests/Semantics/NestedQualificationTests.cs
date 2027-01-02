using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class NestedQualificationTests
{
    [Trait("Tier", "1")]
    [Theory]
    [InlineData("A.B.C", 5, 3)]
    [InlineData("A.B.C", 3, 1)]
    [InlineData("A.B.C", 1, -1)]
    [InlineData(".B", 2, -1)]
    public void PrefixSearchExcludesThePreviousSplitAndEmptyPrefixes(string name, int before, int expected)
    {
        Assert.Equal(expected, NestedQualification.PreviousDot(name, before));
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LexicalOwnershipUsesIdentityThroughAllParents(bool same)
    {
        var owner = HandBuiltModel.Class("Owner");
        var child = new ClassType("Child", "Probe", owner.Scope, owner, null);

        Assert.Equal(same, NestedQualification.Within(child, same ? owner : HandBuiltModel.Class("Owner")));
    }

    [Trait("Tier", "2")]
    [Theory]
    [InlineData("A.B.C", "direct")]
    [InlineData("A.B.C<int, string>", "family")]
    [InlineData("A.B.Leaf", "nested")]
    public void WholeNamesAndFamiliesPrecedeTheLongestDeclaredPrefix(string text, string expected)
    {
        var f = new TypeResolutionFragments();
        f.Binding.Types.DeclareTopLevelType("A", HandBuiltModel.Class("Short"));
        var owner = HandBuiltModel.Class("Owner");
        f.Binding.Types.DeclareTopLevelType("A.B", owner);
        var leaf = new ClassType("Leaf", "Probe", owner.Scope, owner, null) { Modifiers = DeclarationFragments.Public };
        owner.NestedTypes.Add(leaf);
        var direct = HandBuiltModel.Class("Direct");
        f.Binding.Types.DeclareTopLevelType("A.B.C", direct);
        var family = f.Generic("Family", "Items");
        TypeResolutionFragments.Pack(family.TypeParametersList[0], TypePackKind.Unbracketed);
        f.Binding.Types.DeclareTopLevelType("A.B.C<>", family);

        var result = f.Resolve(text);

        Assert.Empty(f.Binding.Diagnostics.Admitted);
        Assert.Same(expected switch { "direct" => direct, "family" => family, _ => leaf },
            result is ConstructedType closed ? closed.Definition : result);
    }

    [Trait("Tier", "2")]
    [Theory]
    [InlineData("Box.Middle.Missing.Later")]
    [InlineData("Box<int>.Middle.Missing.Later")]
    [InlineData("Box<int>.Missing<string>.Later<int>")]
    public void OnlyTheFirstMissingSegmentIsReportedAtItsToken(string text)
    {
        var f = new TypeResolutionFragments();
        var box = text.StartsWith("Box.", StringComparison.Ordinal) ? HandBuiltModel.Class("Box") : f.Generic("Box", "T");
        f.Binding.Types.DeclareTopLevelType(box.Name, box);
        box.NestedTypes.Add(new ClassType("Middle", "Probe", box.Scope, box, null) { Modifiers = DeclarationFragments.Public });

        Assert.Same(ErrorType.Instance, f.Resolve(text));

        var diagnostic = Assert.Single(f.Binding.Diagnostics.Admitted);
        Assert.Same(ProgramModelDiagnostics.UnresolvedType, diagnostic.Descriptor);
        var range = Assert.IsType<SourceRange>(diagnostic.Location);
        Assert.Equal(text.IndexOf("Missing", StringComparison.Ordinal), range.Offset);
        Assert.Equal("Missing".Length, range.Length);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void NoDeclaredPrefixLeavesTheWholeNameForNormalResolution()
    {
        var f = new TypeResolutionFragments();

        Assert.Same(ErrorType.Instance, f.Resolve("Unknown.Container.Leaf"));

        var diagnostic = Assert.Single(f.Binding.Diagnostics.Admitted);
        Assert.Contains("Unknown.Container.Leaf", diagnostic.Message, StringComparison.Ordinal);
        Assert.Empty(f.Binding.Built.Model.TypeNamings.Namings);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void AContinuationClosesThroughTheInterveningNonGenericMember()
    {
        var f = new TypeResolutionFragments();
        var outer = f.Generic("Outer", "T");
        var middle = new ClassType("Middle", "Probe", outer.Scope, outer, null) { Modifiers = DeclarationFragments.Public };
        outer.NestedTypes.Add(middle);
        var inner = new ClassType("Inner<>", "Probe", middle.Scope, middle, null) { Modifiers = DeclarationFragments.Public };
        _ = DeclarationFragments.Parameter(inner, inner.Scope, "U");
        middle.NestedTypes.Add(inner);
        var leaf = new ClassType("Leaf", "Probe", inner.Scope, inner, null) { Modifiers = DeclarationFragments.Public };
        inner.NestedTypes.Add(leaf);

        var result = Assert.IsType<ConstructedType>(f.Resolve("Outer<int>.Middle.Inner<string>.Leaf"));

        Assert.Empty(f.Binding.Diagnostics.Admitted);
        Assert.Same(leaf, result.Definition);
        Assert.Same(inner, result.Enclosing!.Definition);
        Assert.Same(f.Binding.Built.Type("String"), Assert.Single(result.Enclosing.TypeArguments));
        Assert.Same(middle, result.Enclosing.Enclosing!.Definition);
        Assert.Same(outer, result.Enclosing.Enclosing.Enclosing!.Definition);
        Assert.Equal([outer, middle, inner, leaf], f.Binding.Built.Model.TypeNamings.Namings.Select(n => n.NamedType));
    }

    [Trait("Tier", "2")]
    [Theory]
    [InlineData("lexical")]
    [InlineData("construction")]
    [InlineData("clone")]
    public void OnlyTheLexicalOwnerKeepsABareNameOpen(string context)
    {
        var f = new TypeResolutionFragments();
        var owner = f.Generic("Box", "T");
        var nested = new ClassType("Inner", "Probe", owner.Scope, owner, null);
        owner.NestedTypes.Add(nested);
        var enclosing = Assert.IsType<ConstructedType>(f.Resolve("Box<int>"));
        var scope = context switch
        {
            "construction" => new ConstructionScope(owner.Scope, enclosing),
            "clone" => new CloneScope(owner.Scope, owner, owner.Scope) { Arguments = enclosing.TypeArguments },
            _ => owner.Scope,
        };

        var actual = f.Resolver.CloseNamed(new TypeResult(nested), scope, "Inner", ParsedSyntax.Expression("Inner"));

        if(context == "lexical")
        {
            Assert.Same(nested, actual);
        }
        else
        {
            Assert.Same(enclosing, Assert.IsType<ConstructedType>(actual).Enclosing);
        }
    }
}