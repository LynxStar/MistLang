using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ExposureDecisionTests
{
    [Theory]
    [InlineData("parameter type", Accessibility.Public, Accessibility.Internal, true)]
    [InlineData("parameter type", Accessibility.Public, Accessibility.Public, false)]
    [InlineData("parameter type", Accessibility.Internal, Accessibility.Internal, false)]
    [InlineData("parameter type", Accessibility.Private, Accessibility.Internal, false)]
    [InlineData("constraint type", Accessibility.Public, Accessibility.Internal, true)]
    [InlineData("constraint type", Accessibility.Public, Accessibility.Public, false)]
    [InlineData("constraint type", Accessibility.Internal, Accessibility.Internal, false)]
    [InlineData("return type", Accessibility.Public, Accessibility.Internal, true)]
    [InlineData("return type", Accessibility.Public, Accessibility.Public, false)]
    [InlineData("property type", Accessibility.Public, Accessibility.Internal, true)]
    [InlineData("property type", Accessibility.Public, Accessibility.Public, false)]
    [InlineData("property type", Accessibility.Internal, Accessibility.Internal, false)]
    public void AnExtensionMemberExposesOnlyTypesAsAccessibleAsItself(string position, Accessibility member, Accessibility exposed, bool refused)
    {
        var integer = HandBuiltModel.Class("Int32");
        var hidden = Hidden(exposed);
        var block = new ExtensionBlock("n", "Probe", new Scope(null), null) { ResolvedReceiverType = integer };
        var modifiers = new MemberModifiers { Accessibility = member };

        if(position == "property type")
        {
            block.PropertiesList.Add(new Property("Twice", hidden, modifiers) { DeclarationNode = HandBuiltModel.Node(20) });
        }
        else
        {
            var method = new Method("Twice", position == "return type" ? hidden : integer,
                position == "parameter type" ? [new Parameter("item", hidden)] : [], modifiers)
            {
                DeclarationNode = HandBuiltModel.Node(20),
            };

            if(position == "constraint type")
            {
                DeclarationFragments.Parameter(method, new Scope(null), "T").ConstraintsList.Add(new TypeConstraint(hidden));
            }

            block.MethodsList.Add(method);
        }

        Expect(Exposures.Of(block, hidden.Assembly), refused ? position : null, "Twice");
    }

    [Fact]
    public void AnExtensionMemberLeavesATypeItCannotReachToTheNamingRule()
    {
        var hidden = Hidden(Accessibility.Internal);
        var block = new ExtensionBlock("n", "Probe", new Scope(null), null) { ResolvedReceiverType = HandBuiltModel.Class("Int32") };
        block.MethodsList.Add(new Method("Twice", hidden, [], DeclarationFragments.Public) { DeclarationNode = HandBuiltModel.Node(20) });

        Expect(Exposures.Of(block, new MistAssembly("App", MistAssemblyKind.Self)), null, "Twice");
    }

    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Internal, false, true)]
    [InlineData(Accessibility.Public, Accessibility.Internal, true, true)]
    [InlineData(Accessibility.Public, Accessibility.Public, false, false)]
    [InlineData(Accessibility.Internal, Accessibility.Internal, false, false)]
    public void AnAliasIsConstrainedOnlyByTypesAsAccessibleAsItself(Accessibility access, Accessibility constraint, bool byConstructor, bool refused)
    {
        var hidden = Hidden(constraint);
        var alias = new TypeAlias("Pair", "Probe", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = HandBuiltModel.Class("List"),
            Modifiers = DeclarationFragments.Public with { Accessibility = access },
        };
        DeclarationFragments.Parameter(alias, new Scope(null), "T").ConstraintsList.Add(
            byConstructor ? new ConstructorConstraint([hidden]) : new TypeConstraint(hidden));

        Expect(Exposures.Of(alias), refused ? "constraint type" : null, alias.Name);
    }

    private static ClassType Hidden(Accessibility access)
    {
        var hidden = HandBuiltModel.Class("Hidden");
        hidden.Modifiers = DeclarationFragments.Public with { Accessibility = access };
        return hidden;
    }

    private static void Expect(IEnumerable<Exposure> exposures, string? position, string by)
    {
        Assert.Equal(position is null ? [] : [(position, by)], exposures.Where(found => found.IsRefused).Select(found => (found.Position, found.By.Name)));
    }
}