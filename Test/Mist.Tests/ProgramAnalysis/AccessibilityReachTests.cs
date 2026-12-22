using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AccessibilityReachTests
{
    [Theory]
    [InlineData("field", true)]
    [InlineData("field", false)]
    [InlineData("property", true)]
    [InlineData("property", false)]
    public void AnInheritedInternalMemberNamedAloneStaysInItsAssembly(string kind, bool otherAssembly)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var assembly = otherAssembly ? new MistAssembly("Lib", MistAssemblyKind.Reference) : MistAssembly.Synthetic;
        var widget = new ClassType("Widget", "Lib", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Assembly = assembly,
            Modifiers = DeclarationFragments.Public,
        };
        var modifiers = DeclarationFragments.Public with { Accessibility = Accessibility.Internal };
        var derived = fragment.Class("Sub");
        derived.BaseType = widget;
        fragment.Owner = derived;
        fragment.Root = kind == "field"
            ? new FieldReferenceExpression(HandBuiltModel.Node(30),
                new Field("inner", integer, OwnershipKind.Unrestricted, modifiers) { DeclaringType = widget })
            : new PropertyReferenceExpression(HandBuiltModel.Node(30),
                new Property("Inner", integer, modifiers) { DeclaringType = widget, Getter = new PropertyAccessor { IsAuto = true } });

        Expect(fragment, otherAssembly ? "MIST0159" : null);
    }

    private static void Expect(DeclarationFragments fragment, string? number)
    {
        Assert.Equal(number is null ? [] : [number], fragment.Run(new AccessibilityAnalyzer()).Select(found => found.Number.Value));
    }
}