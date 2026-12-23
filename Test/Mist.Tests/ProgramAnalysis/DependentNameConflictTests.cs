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

        switch(member)
        {
            case "property":
                box.PropertiesList.Add(new Property(named, fragment.Built.Type("Int32"), DeclarationFragments.Public));
                break;
            case "method":
                _ = DeclarationFragments.Method(box, named, fragment.Built.Type("Int32"));
                break;
            case "nested-type":
                _ = fragment.Class(named, box);
                break;
            default:
                box.FieldsList.Add(new Field(named, fragment.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public));
                break;
        }

        Assert.Equal(conflicts, DeclarationShapeAnalyzer.DependentNameConflicts(box).Contains(parameter));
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
        box.FieldsList.Add(new Field("Items", fragment.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public));

        Assert.Empty(DeclarationShapeAnalyzer.DependentNameConflicts(box));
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
    [InlineData("inherited", false)]
    [InlineData("other-name", false)]
    [InlineData("dependent", false)]
    [InlineData("pack", false)]
    public void AMemberNamedLikeAnOrdinaryParameterOfItsTypeRepeatsItsName(string member, bool repeats)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var root = fragment.Class("Root");
        var box = fragment.Class("Box");
        box.BaseType = root;
        var shape = fragment.Abstract("IShape");
        MemberType type = member == "abstract" ? shape : box;
        var parameter = DeclarationFragments.Parameter(type, type.Scope, "U");
        parameter.IsDependent = member == "dependent";
        parameter.PackKind = member == "pack" ? TypePackKind.Unbracketed : parameter.PackKind;

        switch(member)
        {
            case "field":
                box.FieldsList.Add(new Field("U", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public));
                break;
            case "property":
                box.PropertiesList.Add(new Property("U", integer, DeclarationFragments.Public));
                break;
            case "explicit":
                box.MethodsList.Add(new Method("U", integer, [], DeclarationFragments.Public) { DeclaringType = box, ImplementedClosing = shape });
                break;
            default:
                _ = DeclarationFragments.Method(member == "inherited" ? root : type, member == "other-name" ? "V" : "U", integer);
                break;
        }

        Assert.Equal(repeats ? ["U"] : [], DeclarationShapeAnalyzer.MembersNamedLikeParameters(type).Select(named => named.Name));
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
        box.MethodsList.Add(new Method("U", integer, [new Parameter("p", integer)], DeclarationFragments.Public) { DeclarationNode = HandBuiltModel.Node(30), DeclaringType = box });

        var finding = Assert.Single(fragment.Run(new DeclarationShapeAnalyzer()), each => each.Number.Value == "MIST0724");

        Assert.Equal(21, finding.Position().Start.Column);
        Assert.Equal("Member 'U' has the same name as type parameter 'U' of 'Box'. Rename one of them.", finding.Message);
    }
}