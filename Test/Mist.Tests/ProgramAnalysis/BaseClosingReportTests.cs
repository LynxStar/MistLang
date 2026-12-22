using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class BaseClosingReportTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly AbstractType sized;

    public BaseClosingReportTests()
    {
        ring = fragment.Class("Ring<>");
        _ = HandBuiltSlots.Generic(ring, "Capacity", slots.Int);
        sized = fragment.Abstract("ISized<>");
        _ = HandBuiltSlots.Generic(sized, "N", slots.Int);
    }

    private ClassType Derived(string name = "Fixed")
    {
        var body = DeclarationFragments.At<TypeBodyDeclarationNode>(30);
        body.BaseList = DeclarationFragments.At<BaseListNode>(40);
        body.BaseList.First = DeclarationFragments.At<BaseTypeRefNode>(40);
        body.BaseList.BaseTypeRefs = [DeclarationFragments.At<BaseTypeRefNode>(50)];
        var declaration = DeclarationFragments.At<BodyTypeTypeDeclarationNode>(30);
        declaration.TypeBody = body;
        var type = new ClassType(name, "Refusal", new Scope(null), null, declaration) { Modifiers = DeclarationFragments.Public };
        fragment.Types.Add(type);
        return type;
    }

    private ConstructedType Unnamed(IMistType definition)
    {
        return slots.Closed(definition, UnknownType.Instance);
    }

    [Theory]
    [InlineData(true, 41, "'Ring<unknown>' names no single value of 'Capacity'")]
    [InlineData(false, 51, "'ISized<unknown>' names no single value of 'N'")]
    public void ABaseThatNamesNoValueIsRefusedAtItsOwnEntry(bool concrete, int column, string message)
    {
        var type = Derived();
        type.BaseType = concrete ? Unnamed(ring) : slots.Closed(ring, slots.Literal(15));
        type.BaseAbstractTypes.Add(concrete ? slots.Closed(sized, slots.Literal(15)) : Unnamed(sized));

        var finding = Assert.Single(fragment.Run(new BaseClosingAnalyzer()));

        Assert.Equal(ProgramModelDiagnostics.ClosingHasNoValue.Number, finding.Number);
        Assert.Equal(column, finding.Position().Start.Column);
        Assert.Contains(message, finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbstractDerivedFromSuchAClosingIsAdmitted()
    {
        fragment.Abstract("ISub").BaseAbstractTypes.Add(Unnamed(sized));

        Assert.Empty(fragment.Run(new BaseClosingAnalyzer()));
    }

    [Fact]
    public void AConformanceDeclaredByAWithBlockIsRefusedThere()
    {
        var type = Derived();
        type.ConformancesList.Add(new ConformanceDeclaration(type, Unnamed(sized), "Refusal", [], [], HandBuiltModel.Node(70)));

        Assert.Equal(71, Assert.Single(fragment.Run(new BaseClosingAnalyzer())).Position().Start.Column);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANewtypeIsRefusedOnlyWhereItsSourceIsNot(bool sourceRefused)
    {
        var source = Derived("Sub");
        source.BaseType = sourceRefused ? Unnamed(ring) : slots.Closed(ring, slots.Literal(15));
        var clone = Derived("Copy");
        clone.CloneSource = source;
        clone.NewtypeDeclaration = DeclarationFragments.At<NewtypeDeclarationNode>(80);
        clone.BaseType = Unnamed(ring);

        Assert.Equal(sourceRefused ? 41 : 81, Assert.Single(fragment.Run(new BaseClosingAnalyzer())).Position().Start.Column);
    }

    [Fact]
    public void AConstructorlessTypeOverSuchABaseIsLeftToThisRuleAlone()
    {
        Derived().BaseType = Unnamed(ring);

        Assert.Empty(fragment.Run(new DefaultabilityAnalyzer()));
        _ = Assert.Single(fragment.Run(new BaseClosingAnalyzer()));
    }
}