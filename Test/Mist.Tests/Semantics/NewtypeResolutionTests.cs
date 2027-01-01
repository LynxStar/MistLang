using Mist.Generated;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.NewtypeFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class NewtypeResolutionTests
{
    [Fact]
    public void AClonedField_HasTheSourceMemberType()
    {
        var f = new BindingFragments();
        var position = Position(f);
        _ = f.Local("pos", position);
        var local = BindLocal(f, "var x = pos.X;");

        var access = Assert.IsType<MemberAccessExpression>(local.Initializer);
        var field = Assert.IsType<FieldResult>(access.Member).Field;
        Assert.Same(position, field.DeclaringType);
        Assert.Equal("X", field.Name);
        Assert.Same(f.Built.Type("Int32"), local.Local.Type);
    }

    [Fact]
    public void AClonedMethod_HasTheSourceReturnType()
    {
        var f = new BindingFragments();
        var position = Position(f);
        _ = f.Local("pos", position);
        var local = BindLocal(f, "var d = pos.Describe();");

        var method = Assert.Single(position.MethodsList);
        Assert.Same(method, Assert.IsType<InvocationExpression>(local.Initializer).Method);
        Assert.Same(position, method.DeclaringType);
        Assert.Same(f.Built.Type("String"), local.Local.Type);
    }

    [Fact]
    public void AClonedClassMethod_HasTheSourceReturnType()
    {
        var f = new BindingFragments();
        var actor = Actor(f);
        _ = f.Local("actor", actor);
        var local = BindLocal(f, "var n = actor.GetName();");

        var method = Assert.Single(actor.MethodsList);
        Assert.Same(method, Assert.IsType<InvocationExpression>(local.Initializer).Method);
        Assert.Same(actor, method.DeclaringType);
        Assert.Same(f.Built.Type("String"), local.Local.Type);
    }

    [Fact]
    public void APrivateFieldOfAClone_ResolvesToTheClonesFieldInsideAndOutsideIt()
    {
        var f = new BindingFragments();
        var actor = Actor(f);
        _ = f.Local("actor", actor);
        var local = BindLocal(f, "var n = actor.name;");

        var field = Assert.Single(actor.FieldsList);
        Assert.Equal("name", field.Name);
        Assert.Equal(Accessibility.Private, field.Modifiers.Accessibility);
        Assert.Same(actor, field.DeclaringType);
        Assert.Same(f.Built.Type("String"), local.Local.Type);

        var outside = Assert.IsType<MemberAccessExpression>(local.Initializer);
        Assert.Same(actor, Assert.IsType<LocalReferenceExpression>(outside.Receiver).Type);
        var constructor = Assert.Single(actor.ConstructorsList);
        var target = AssignmentTarget(Assert.Single(constructor.Body!.Statements));
        var getter = Assert.Single(actor.MethodsList);
        var read = Assert.IsType<ReturnStatement>(Assert.Single(getter.Body!.Statements));
        var returned = Assert.IsType<MemberAccessExpression>(read.Value);
        Assert.Same(actor, Assert.IsType<ThisExpression>(target.Receiver).Type);
        Assert.Same(actor, Assert.IsType<ThisExpression>(returned.Receiver).Type);

        foreach(var access in new[] { outside, target, returned })
        {
            Assert.Equal(field.Name, access.MemberName);
            var result = Assert.IsType<FieldResult>(access.Member);
            Assert.Same(field, result.Field);
            Assert.Same(actor, result.DeclaringType);
        }
    }

    [Fact]
    public void Construction_SelectsTheClonesOwnConstructor()
    {
        var f = new BindingFragments();
        var position = Position(f);
        var creation = Assert.IsType<NewExpression>(BindLocal(f, "var p = new Position(1, 2);").Initializer);

        Assert.NotNull(creation.Constructor);
        Assert.Equal(Accessibility.Public, creation.Constructor.Modifiers.Accessibility);
        Assert.Same(position, creation.Constructor.DeclaringType);
        Assert.Same(Assert.Single(position.ConstructorsList), creation.Constructor);
        Assert.Equal(2, creation.Constructor.ParametersList.Count);
        Assert.All(creation.Constructor.ParametersList, p => Assert.Same(f.Built.Type("Int32"), p.Type));
        Assert.Same(position, creation.Type);
        Assert.Equal("Probe.Position", creation.Type.FullyQualifiedName);

        Assert.Collection(creation.Constructor.Body!.Statements,
            first => checkField(first, "X"), second => checkField(second, "Y"));

        void checkField(Statement statement, string name)
        {
            var target = AssignmentTarget(statement);
            var field = Assert.IsType<FieldResult>(target.Member).Field;
            Assert.Same(position, Assert.IsType<ThisExpression>(target.Receiver).Type);
            Assert.Same(position, field.DeclaringType);
            Assert.Equal(Accessibility.Public, field.Modifiers.Accessibility);
            Assert.Equal(name, field.Name);
        }
    }

    [Fact]
    public void TheClonedClassConstructor_IsPublicAndTakesTheSourceParameter()
    {
        var f = new BindingFragments();
        var actor = Actor(f);
        var creation = Assert.IsType<NewExpression>(BindLocal(f, "var actor = new Actor(\"Hero\");").Initializer);

        var constructor = Assert.Single(actor.ConstructorsList);
        Assert.Same(constructor, creation.Constructor);
        Assert.Same(actor, constructor.DeclaringType);
        Assert.Equal(Accessibility.Public, constructor.Modifiers.Accessibility);
        Assert.Same(f.Built.Type("String"), Assert.Single(constructor.ParametersList).Type);
    }

    private static MemberAccessExpression AssignmentTarget(Statement statement)
    {
        var write = Assert.IsType<ExpressionStatement>(statement);
        return Assert.IsType<MemberAccessExpression>(Assert.IsType<AssignmentExpression>(write.Expression).Target);
    }

    private static ClassType Actor(BindingFragments f)
    {
        var syntax = ParsedSyntax.Parse("""
            public class Entity
            {
                private string name;
                public Entity(string name) { this.name = name; }
                public string GetName() { return this.name; }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration);
        f.Register(new ClassType("Entity", "Probe", f.Types, null, syntax));
        return Assert.IsType<ClassType>(Clone(f, "public type Actor = new Entity;"));
    }

    private static StructType Position(BindingFragments f)
    {
        var syntax = ParsedSyntax.Parse("""
            public struct Point
            {
                public int X;
                public int Y;
                public Point(int x, int y) { this.X = x; this.Y = y; }
                public string Describe() { return "pt"; }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration);
        f.Register(new StructType("Point", "Probe", f.Types, null, syntax));
        return Assert.IsType<StructType>(Clone(f, "public type Position = new Point;"));
    }
}