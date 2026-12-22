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

    [Theory]
    [InlineData("method", Accessibility.Private, false, true)]
    [InlineData("method", Accessibility.Protected, false, true)]
    [InlineData("method", Accessibility.Internal, false, false)]
    [InlineData("method", Accessibility.Internal, true, true)]
    [InlineData("method", Accessibility.Public, true, false)]
    [InlineData("property", Accessibility.Private, false, true)]
    [InlineData("property", Accessibility.Public, false, false)]
    public void AWithBlockMapsOnlyMembersItCanReach(string kind, Accessibility access, bool otherAssembly, bool refused)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var safe = fragment.Class("Safe");
        var open = Abstract(fragment, "IOpen", Accessibility.Public);
        var modifiers = DeclarationFragments.Public with { Accessibility = access };
        MemberMapping mapping = kind == "method"
            ? new MethodMapping(new Method("Reveal", integer, [], modifiers) { DeclaringType = safe }, DeclarationFragments.Method(open, "Open", integer), open)
            : new PropertyMapping(new Property("Code", integer, modifiers) { DeclaringType = safe },
                new Property("Open", integer, DeclarationFragments.Public) { DeclaringType = open }, open);
        safe.ConformancesList.Add(new ConformanceDeclaration(safe, open, "Refusal", [mapping], [], HandBuiltModel.Node(30))
        {
            Assembly = otherAssembly ? new MistAssembly("App", MistAssemblyKind.Self) : safe.Assembly,
        });

        Expect(fragment, refused ? "MIST0159" : null);
    }

    private static void Expect(DeclarationFragments fragment, string? number)
    {
        Assert.Equal(number is null ? [] : [number], fragment.Run(new AccessibilityAnalyzer()).Select(found => found.Number.Value));
    }

    private static AbstractType Abstract(DeclarationFragments fragment, string name, Accessibility access)
    {
        var type = fragment.Abstract(name);
        type.Modifiers = type.Modifiers with { Accessibility = access };
        return type;
    }
}