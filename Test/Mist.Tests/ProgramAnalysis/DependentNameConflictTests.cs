using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A dependent parameter sharing a name with a member of its own type (dependent-types 6.5): the value
/// property the parameter projects would be a second member of that name.
/// </summary>
public sealed class DependentNameConflictTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("field", true)]
    [InlineData("property", true)]
    [InlineData("method", true)]
    [InlineData("nested-type", true)]
    [InlineData("nested-alias", true)]
    [InlineData("qualified-method", true)]
    [InlineData("other-name", false)]
    [InlineData("ordinary-parameter", false)]
    public void AMemberNamedLikeADependentParameterConflictsWithIt(string member, bool conflicts)
    {
        var fragment = new DeclarationFragments();
        var box = fragment.Class("Box");
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "N");
        parameter.IsDependent = member != "ordinary-parameter";
        parameter.Domain = fragment.Built.Type("Int32");
        var named = member == "other-name" ? "Count" : "N";

        var integer = fragment.Built.Type("Int32");
        var closing = member == "qualified-method" ? fragment.Abstract("IShape") : null;
        var declaration = member switch
        {
            "property" => new DeclaredName(named, new Property(named, integer, DeclarationFragments.Public), DeclaredNameKind.Property, null, null),
            "method" or "qualified-method" => new DeclaredName(named, new Method(named, integer, [], DeclarationFragments.Public), DeclaredNameKind.Method, closing, null),
            "nested-type" => new DeclaredName(named, fragment.Class(named, box), DeclaredNameKind.NestedType, null, null),
            "nested-alias" => new DeclaredName(named, fragment.Alias(named, integer, box), DeclaredNameKind.NestedType, null, null),
            _ => new DeclaredName(named, new Field(named, integer, OwnershipKind.Unrestricted, DeclarationFragments.Public), DeclaredNameKind.Field, null, null),
        };

        Assert.Equal(conflicts, DeclarationShapeAnalyzer.DependentNameConflicts(box, [declaration]).Contains(parameter));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void APackSharingAMembersNameProjectsNothingToConflictWith()
    {
        var fragment = new DeclarationFragments();
        var box = fragment.Class("Box");
        var pack = DeclarationFragments.Parameter(box, box.Scope, "Items");
        pack.IsDependent = true;
        pack.PackKind = TypePackKind.Unbracketed;
        var field = new Field("Items", fragment.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public);

        Assert.Empty(DeclarationShapeAnalyzer.DependentNameConflicts(box, [new DeclaredName(field.Name, field, DeclaredNameKind.Field, null, null)]));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheConflictIsReportedOnceAtTheTypesDeclaration()
    {
        var fragment = new DeclarationFragments();
        var box = fragment.Class("Box");
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "N");
        parameter.IsDependent = true;
        parameter.Domain = fragment.Built.Type("Int32");
        box.FieldsList.Add(new Field("N", fragment.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public));

        var finding = Assert.Single(fragment.Run(new DeclarationShapeAnalyzer()));

        Assert.Equal("MIST0282", finding.Number.Value);
        Assert.Equal(11, finding.Position().Start.Column);
        Assert.Contains("'N' conflicts with member 'N' declared in type 'Box'", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("field", true)]
    [InlineData("property", true)]
    [InlineData("method", true)]
    [InlineData("abstract", true)]
    [InlineData("explicit", false)]
    [InlineData("other-name", false)]
    [InlineData("dependent", false)]
    [InlineData("pack", false)]
    public void AMemberNamedLikeAnOrdinaryParameterOfItsTypeRepeatsItsName(string member, bool repeats)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var box = fragment.Class("Box");
        var shape = fragment.Abstract("IShape");
        MemberType type = member == "abstract" ? shape : box;
        var parameter = DeclarationFragments.Parameter(type, type.Scope, "U");
        parameter.IsDependent = member == "dependent";
        parameter.PackKind = member == "pack" ? TypePackKind.Unbracketed : parameter.PackKind;

        var name = member == "other-name" ? "V" : "U";
        var declaration = member switch
        {
            "field" => new DeclaredName(name, new Field(name, integer, OwnershipKind.Unrestricted, DeclarationFragments.Public), DeclaredNameKind.Field, null, null),
            "property" => new DeclaredName(name, new Property(name, integer, DeclarationFragments.Public), DeclaredNameKind.Property, null, null),
            _ => new DeclaredName(name, new Method(name, integer, [], DeclarationFragments.Public), DeclaredNameKind.Method,
                member == "explicit" ? shape : null, null),
        };

        Assert.Equal(repeats ? ["U"] : [],
            DeclarationShapeAnalyzer.MembersNamedLikeParameters(type, [declaration]).Select(named => named.Name));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void DeclaredNamesExcludeInheritedMembers()
    {
        var fragment = new DeclarationFragments();
        var root = fragment.Class("Root");
        var box = fragment.Class("Box");
        box.BaseType = root;
        _ = DeclarationFragments.Method(root, "U", fragment.Built.Type("Int32"));

        Assert.Empty(DeclaredNames.Collect(box));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMemberNamedLikeAnOrdinaryParameterIsReportedOnceAtTheFirstDeclarationOfTheName()
    {
        var fragment = new DeclarationFragments();
        var box = fragment.Class("Box");
        _ = DeclarationFragments.Parameter(box, box.Scope, "U");
        var integer = fragment.Built.Type("Int32");
        _ = DeclarationFragments.Method(box, "U", integer);
        box.FieldsList.Add(new Field("U", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclarationNode = HandBuiltModel.Node(10) });
        box.MethodsList.Add(new Method("U", integer, [new Parameter("p", integer)], DeclarationFragments.Public) { DeclarationNode = HandBuiltModel.Node(30), DeclaringType = box });

        var finding = Assert.Single(fragment.Run(new DeclarationShapeAnalyzer()), each => each.Number.Value == "MIST0724");

        Assert.Equal(21, finding.Position().Start.Column);
        Assert.Equal("Member 'U' has the same name as type parameter 'U' of 'Box'. Rename one of them.", finding.Message);
    }
}