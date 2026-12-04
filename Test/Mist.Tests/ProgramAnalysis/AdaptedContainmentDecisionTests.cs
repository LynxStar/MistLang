using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class AdaptedContainmentDecisionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAdapterClosesItsEffectiveStorage(bool storesResource)
    {
        var result = HandBuiltModel.Class("Result<>");
        var stored = DeclarationFragments.Parameter(result, result.Scope, "T");
        result.FieldsList.Add(new Field("Stored", stored, OwnershipKind.Unrestricted, default) { DeclaringType = result });

        var owner = HandBuiltModel.Class("Program");
        var method = DeclarationFragments.Method(owner, "Adapt", HandBuiltModel.Struct("Void"));
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        parameter.DeclaringMethod = method;
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var closing = TypeSubstitution.ForMethod(method, [resource]);
        var site = HandBuiltModel.Node();
        IMistType payload = storesResource ? resource : HandBuiltModel.Struct("Int32");
        TypeClosing[] uses =
        [
            new(result, [parameter], null, HandBuiltModel.Node(), method.Scope),
            new(result, [payload], null, site, BoundIn: null),
        ];
        var call = new TypeArgumentClosing(parameter, resource, site, closing, HasAdaptedStorage: true);

        var findings = ClosedContainment.FindViolations(uses, new TypeInterner(), [call]);

        if(!storesResource)
        {
            Assert.Empty(findings);
            return;
        }

        var (node, violation) = Assert.Single(findings);
        Assert.Same(site, node);
        Assert.Equal("Stored", violation.Slot);
        Assert.Same(resource, Assert.Single(violation.Container.TypeArguments));
    }
}