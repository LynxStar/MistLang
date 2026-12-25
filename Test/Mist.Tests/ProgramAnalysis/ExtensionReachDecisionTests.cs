using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ExtensionReachDecisionTests
{
    private static readonly MistAssembly Library = new("Lib", MistAssemblyKind.Reference);

    private static readonly MistAssembly App = new("App", MistAssemblyKind.Self);

    [Theory]
    [InlineData("return", Accessibility.Internal)]
    [InlineData("return", Accessibility.Private)]
    [InlineData("parameter", Accessibility.Internal)]
    [InlineData("constraint", Accessibility.Internal)]
    [InlineData("property", Accessibility.Internal)]
    [InlineData("receiver", Accessibility.Internal)]
    public void AMemberThatIsNotPublicIsRefusedFromAnotherProjectWhereItNamesAHiddenType(string position, Accessibility access)
    {
        var hidden = Hidden();
        var use = Use(position, hidden, access);

        var refusal = ExtensionReach.Decide(null, App, use);

        Assert.True(refusal?.IsMember);
        Assert.Same(hidden, refusal!.Hidden);
        Assert.Null(ExtensionReach.Decide(null, Library, use));
    }

    [Theory]
    [InlineData(Accessibility.Internal, true)]
    [InlineData(Accessibility.Private, false)]
    [InlineData(Accessibility.Public, false)]
    public void AMemberNamingOnlyPublicTypesIsRefusedFromAnotherProjectWhereItIsInternal(Accessibility access, bool refused)
    {
        var text = HandBuiltModel.Class("String");
        var alias = new TypeAlias("Text", "Probe", new Scope(null), null, new TypeAliasDeclarationNode())
        {
            AliasedType = text,
            Assembly = Library,
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Internal },
        };

        foreach(var use in new[] { Use("return", text, access), Use("return", alias, access), Use("receiver", alias, access), Use("property", text, access) })
        {
            var refusal = ExtensionReach.Decide(null, App, use);

            Assert.Equal(refused, refusal?.IsMember == true);
            Assert.Null(refusal?.Hidden);
            Assert.Null(ExtensionReach.Decide(null, Library, use));
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnInternalMemberACloneRepeatsFromItsSourceIsAdmitted(bool isClone, bool refused)
    {
        var owner = HandBuiltModel.Class("Owner");
        if(isClone)
        {
            owner.CloneSource = HandBuiltModel.Class("Source");
            owner.CloneSource.Assembly = Library;
        }

        var refusal = ExtensionReach.Decide(owner, App, Use("return", HandBuiltModel.Class("String"), Accessibility.Internal));

        Assert.Equal(refused, refusal is not null);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void APublicMemberIsRefusedOnlyThroughAReceiverTheUseCannotReach(bool isStatic, bool refused)
    {
        var hidden = Hidden();
        var refusal = ExtensionReach.Decide(null, App, Use("receiver", hidden, Accessibility.Public, isStatic));

        Assert.Equal(refused ? hidden : null, refusal?.Hidden);
        Assert.NotEqual(true, refusal?.IsMember);
    }

    [Fact]
    public void AClosedMemberIsJudgedByWhatItsDeclarationNames()
    {
        var hidden = Hidden();
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var declared = Use("return", parameter, Accessibility.Private);
        var source = declared.Block.MethodsList[0];
        var closed = new Method(source.Name, hidden, [], source.Modifiers) { DeclaringBlock = declared.Block, SourceDeclaration = source };
        var call = new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(hidden, 1), [], hidden, closed, []);

        Assert.Null(ExtensionReach.Decide(null, App, ExtensionReach.Of(call)!));
    }

    [Theory]
    [InlineData("return", false, false, true)]
    [InlineData("return", false, true, false)]
    [InlineData("receiver", true, false, false)]
    [InlineData("receiver", true, true, false)]
    public void ANewtypeCloneIsRefusedOnlyWhatAnotherProjectsSourceReachesFromAVisibleValue(
        string position, bool throughHidden, bool sameProject, bool refused)
    {
        var hidden = Hidden();
        var source = HandBuiltModel.Class("Source");
        source.Assembly = sameProject ? App : Library;
        var clone = HandBuiltModel.Class("Clone");
        clone.CloneSource = source;
        var use = Use(position, hidden, Accessibility.Internal);

        var refusal = ExtensionReach.Decide(clone, App, throughHidden ? use with { Through = hidden } : use);

        Assert.Equal(refused, refusal is not null);
    }

    private static ClassType Hidden()
    {
        var hidden = HandBuiltModel.Class("Hidden");
        hidden.Assembly = Library;
        hidden.Modifiers = new MemberModifiers { Accessibility = Accessibility.Internal };
        return hidden;
    }

    private static ExtensionUse Use(string position, IMistType named, Accessibility access, bool isStatic = false)
    {
        var text = HandBuiltModel.Class("String");
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            ResolvedReceiverType = position == "receiver" ? named : text,
            Assembly = Library,
        };
        var modifiers = new MemberModifiers { Accessibility = access, IsStatic = isStatic };
        var receiver = HandBuiltModel.Literal(text, 1);

        if(position == "property")
        {
            var property = new Property("Read", named, modifiers) { DeclaringBlock = block };
            return ExtensionReach.Of(new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, property, "Extensions", named) { Block = block })!;
        }

        var method = new Method("Call", position == "return" ? named : text,
            position == "parameter" ? [new Parameter("item", named)] : [], modifiers)
        {
            DeclaringBlock = block,
        };
        block.MethodsList.Add(method);

        if(position == "constraint")
        {
            DeclarationFragments.Parameter(method, new Scope(null), "U").ConstraintsList.Add(new TypeConstraint(named));
        }

        return ExtensionReach.Of(new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, method, text))!;
    }
}