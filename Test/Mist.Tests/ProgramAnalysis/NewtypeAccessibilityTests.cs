using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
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
        var (actor, field) = ActorWithPrivateField(built);
        var receiver = new LocalReferenceExpression(ParsedSyntax.Expression("actor"), new LocalVariable("actor", actor));
        var access = new MemberAccessExpression(ParsedSyntax.Postfix("actor.name"), receiver, field.Name, field.Type,
            member: new FieldResult(field, actor, []));

        Assert.Equal("within the declaring type", AccessDomains.Refusal(owner, MistAssembly.Synthetic, field.Modifiers.Accessibility, actor, receiver.Type));
        var finding = Assert.Single(built.Analyze(new AccessibilityAnalyzer(), access, owner: owner));
        Assert.Equal("MIST0159", finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(access.Node).Location, finding.Location);
    }

    [Fact]
    public void APrivateMemberOfAClone_IsAccessibleInsideIt()
    {
        var built = new HandBuiltModel();
        var (actor, field) = ActorWithPrivateField(built);

        var write = WriteField(actor, field, "name");
        var read = new ReturnStatement(OnThis(actor, field), field.Type);

        Assert.Null(AccessDomains.Refusal(actor, MistAssembly.Synthetic, field.Modifiers.Accessibility, actor, actor));
        Assert.Empty(built.Analyze(new AccessibilityAnalyzer(), write, owner: actor));
        Assert.Empty(built.Analyze(new AccessibilityAnalyzer(), read, owner: actor));
    }

    [Fact]
    public void PublicCloneConstructorsAndFieldWrites_AreAccessible()
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Class("Probe");
        var (actor, _) = ActorWithPrivateField(built);
        var position = HandBuiltModel.Struct("Position");
        position.NewtypeDeclaration = ParsedSyntax.Parse("public type Position = new Point;", MistParser.WithPositions.ParseNewtypeDeclaration);
        position.CloneSource = HandBuiltModel.Struct("Point");
        position.CloneSourceType = position.CloneSource;
        position.Modifiers = DeclarationFragments.Public;

        var text = built.Type("String");
        var integer = built.Type("Int32");
        var actorConstructor = new Constructor("Actor", actor, [new Parameter("name", text)], DeclarationFragments.Public) { DeclaringType = actor };
        var positionConstructor = new Constructor("Position", position,
            [new Parameter("x", integer), new Parameter("y", integer)], DeclarationFragments.Public)
        { DeclaringType = position };
        var createActor = new NewExpression(ParsedSyntax.Expression("new Actor(\"Hero\")"), actor,
            [new LiteralExpression(ParsedSyntax.Expression("\"Hero\""), "Hero", text)], actorConstructor, [], [text]);
        var createPosition = new NewExpression(ParsedSyntax.Expression("new Position(3, 7)"), position,
            [new LiteralExpression(ParsedSyntax.Expression("3"), 3L, integer), new LiteralExpression(ParsedSyntax.Expression("7"), 7L, integer)],
            positionConstructor, [], [integer, integer]);

        Assert.Empty(built.Analyze(new AccessibilityAnalyzer(), createActor, owner: owner));
        Assert.Empty(built.Analyze(new AccessibilityAnalyzer(), createPosition, owner: owner));
        foreach(var (name, parameter) in new[] { ("X", "x"), ("Y", "y") })
        {
            var field = new Field(name, integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = position };
            Assert.Empty(built.Analyze(new AccessibilityAnalyzer(), WriteField(position, field, parameter), owner: position));
        }
    }

    private static AssignmentExpression WriteField(ConcreteType owner, Field field, string parameter)
    {
        var value = new LocalReferenceExpression(ParsedSyntax.Expression(parameter), new LocalVariable(parameter, field.Type));
        return new AssignmentExpression(ParsedSyntax.Expression($"this.{field.Name} = {parameter}"), OnThis(owner, field), value, field.Type);
    }

    private static MemberAccessExpression OnThis(ConcreteType owner, Field field)
    {
        var receiver = new ThisExpression(ParsedSyntax.Expression("this"), owner);
        return new MemberAccessExpression(ParsedSyntax.Postfix($"this.{field.Name}"), receiver, field.Name, field.Type,
            member: new FieldResult(field, owner, []));
    }

    private static (ClassType Actor, Field Field) ActorWithPrivateField(HandBuiltModel built)
    {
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
        return (actor, field);
    }
}