using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class NewtypeAccessibilityTests
{
    [Fact]
    public void APrivateMemberOfAClone_IsInaccessibleOutsideIt()
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Class("Probe");
        var actor = HandBuiltModel.Class("Actor");
        actor.NewtypeDeclaration = ParsedSyntax.Parse("public type Actor = new Entity;", MistParser.WithPositions.ParseNewtypeDeclaration);
        actor.CloneSource = HandBuiltModel.Class("Entity");
        actor.CloneSourceType = actor.CloneSource;
        actor.Modifiers = DeclarationFragments.Public;
        var field = new Field("name", built.Type("String"), OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = actor,
        };
        actor.FieldsList.Add(field);
        var receiver = new LocalReferenceExpression(ParsedSyntax.Expression("actor"), new LocalVariable("actor", actor));
        var access = new MemberAccessExpression(ParsedSyntax.Postfix("actor.name"), receiver, field.Name, field.Type,
            member: new FieldResult(field, actor, []));

        Assert.Equal("within the declaring type", AccessDomains.Refusal(owner, MistAssembly.Synthetic, field.Modifiers.Accessibility, actor, receiver.Type));
        var finding = Assert.Single(built.Analyze(new AccessibilityAnalyzer(), access, owner: owner));
        Assert.Equal("MIST0159", finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(access.Node).Location, finding.Location);
    }
}