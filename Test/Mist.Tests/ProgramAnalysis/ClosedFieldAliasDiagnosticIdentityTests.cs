using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ClosedFieldAliasDiagnosticIdentityTests
{
    [Fact]
    public void AliasAndDirectUsesShareOnlyTheSameClosedFieldDiagnostic()
    {
        var fragment = new DeclarationFragments();
        var box = fragment.Class("Box");
        var boxParameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        box.FieldsList.Add(new Field("Item", boxParameter, default, default)
        {
            DeclaringType = box,
            DeclarationNode = HandBuiltModel.Node(),
        });

        var alias = fragment.Alias("Wrap", box);
        var aliasParameter = DeclarationFragments.Parameter(alias, alias.Scope, "T");
        alias.AliasedType = fragment.Built.Interner.GetOrCreateConstructedType(box, [aliasParameter]);

        var resource = fragment.Class("Resource");
        var otherResource = fragment.Class("OtherResource");
        resource.Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Linear };
        otherResource.Modifiers = resource.Modifiers;

        var registry = fragment.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(box, [resource], HandBuiltModel.Node(20));
        registry.RecordType(alias, [resource], HandBuiltModel.Node(30));
        registry.RecordType(alias, [otherResource], HandBuiltModel.Node(40));

        var findings = fragment.Run(new DisciplineAnalyzer()).Select(diagnostic => (
            diagnostic.Number.Value,
            Type: Assert.IsType<TypeValue>(diagnostic.Arguments[1]).Identity,
            Field: Assert.IsType<NameValue>(diagnostic.Arguments[3]).Name))
            .OrderBy(finding => finding.Type, StringComparer.Ordinal);

        Assert.Equal(
            [
                ("MIST0240", "<synthetic>:Refusal.Box<<synthetic>:Refusal.OtherResource>", "Item"),
                ("MIST0240", "<synthetic>:Refusal.Box<<synthetic>:Refusal.Resource>", "Item"),
            ],
            findings);
    }
}