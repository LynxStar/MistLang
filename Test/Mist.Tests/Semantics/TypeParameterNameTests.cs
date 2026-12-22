using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// A name declared twice in one type parameter list, refused where the list is populated: dependent or
/// not, two parameters of one name are one C# identifier declared twice, and every use of the name is
/// ambiguous between them.
/// </summary>
[Trait("Tier", "1")]
public sealed class TypeParameterNameTests
{
    [Theory]
    [InlineData("dependent-twice", 1)]
    [InlineData("ordinary-then-dependent", 1)]
    [InlineData("ordinary-twice", 1)]
    [InlineData("three-of-one-name", 2)]
    [InlineData("distinct", 0)]
    public void ARepeatedNameIsRefusedAtEachRepeat(string shape, int findings)
    {
        var nodes = shape switch
        {
            "dependent-twice" => new[] { Dependent("N", 10), Dependent("N", 20) },
            "ordinary-then-dependent" => [Ordinary("N", 10), Dependent("N", 20)],
            "ordinary-twice" => [Ordinary("T", 10), Ordinary("T", 20)],
            "three-of-one-name" => [Dependent("N", 10), Ordinary("N", 20), Dependent("N", 30)],
            _ => [Dependent("N", 10), Ordinary("T", 20)],
        };
        var diagnostics = new DiagnosticBag();
        var box = new ClassType("Box<>", "Probe", new Scope(null), null, null);

        TypeParameterPopulator.Populate(
            box, box.Scope, box, new TypeParameterListNode { TypeParameter = nodes[0], TypeParameters = [.. nodes.Skip(1)] }, diagnostics);

        var reported = diagnostics.ToImmutableArray();
        Assert.Equal(findings, reported.Length);
        Assert.All(reported, diagnostic => Assert.Equal("MIST0408", diagnostic.Number.Value));
        Assert.Equal(nodes.Length, box.TypeParametersList.Count);
    }

    [Fact]
    public void TheRepeatIsReportedAtTheLaterDeclaration()
    {
        var diagnostics = new DiagnosticBag();
        var box = new ClassType("Box<>", "Probe", new Scope(null), null, null);

        TypeParameterPopulator.Populate(
            box, box.Scope, box, new TypeParameterListNode { TypeParameter = Dependent("N", 10), TypeParameters = [Dependent("N", 40)] }, diagnostics);

        Assert.Equal(41, Assert.Single(diagnostics.ToImmutableArray()).Position().Start.Column);
    }

    [Theory]
    [InlineData("class", true)]
    [InlineData("generic-class", true)]
    [InlineData("enum", true)]
    [InlineData("newtype", true)]
    [InlineData("class-beside-a-pack", true)]
    [InlineData("alias", false)]
    [InlineData("class-beside-a-dependent-parameter", false)]
    [InlineData("other-name", false)]
    [InlineData("other-case", false)]
    public void ANestedTypeRepeatingItsParentsParameterConflictsWithIt(string shape, bool conflicts)
    {
        var holder = new ClassType("Holder<>", "Probe", new Scope(null), null, null);
        var parameter = new TypeParameter("T", 0, holder.Scope, holder)
        {
            IsDependent = shape.StartsWith("class-beside", StringComparison.Ordinal),
            PackKind = shape == "class-beside-a-pack" ? TypePackKind.Unbracketed : TypePackKind.None,
        };
        holder.TypeParametersList.Add(parameter);
        DeclaredType nested = shape switch
        {
            "generic-class" => new ClassType("T<>", "Probe", holder.Scope, holder, null),
            "enum" => new EnumType("T", "Probe", holder.Scope, holder, null),
            "newtype" => new Newtype("T", "Probe", holder.Scope, holder, new NewtypeDeclarationNode()),
            "alias" => new TypeAlias("T", "Probe", holder.Scope, holder, new TypeAliasDeclarationNode()),
            "other-name" => new ClassType("U", "Probe", holder.Scope, holder, null),
            "other-case" => new ClassType("t", "Probe", holder.Scope, holder, null),
            _ => new ClassType("T", "Probe", holder.Scope, holder, null),
        };

        Assert.Equal(conflicts ? parameter : null, TypeParameterPopulator.NamedLike(nested, holder));
    }

    private static TypeParameterNode Dependent(string name, int offset)
    {
        var node = BindingFragments.At<DependentTypeParameterTypeParameterNode>(offset);
        node.Name = BindingFragments.Token(name);
        node.ValueType = new IntTypePrimitiveTypeNode();
        return node;
    }

    private static TypeParameterNode Ordinary(string name, int offset)
    {
        var node = BindingFragments.At<RegularTypeParameterTypeParameterNode>(offset);
        node.Name = BindingFragments.Token(name);
        return node;
    }
}