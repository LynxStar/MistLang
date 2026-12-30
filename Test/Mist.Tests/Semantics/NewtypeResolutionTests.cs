using Mist.Generated;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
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
        var syntax = ParsedSyntax.Parse("""
            public class Entity
            {
                private string name;
                public Entity(string name) { this.name = name; }
                public string GetName() { return this.name; }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration);
        f.Register(new ClassType("Entity", "Probe", f.Types, null, syntax));
        var actor = Clone(f, "public type Actor = new Entity;");
        _ = f.Local("actor", actor);
        var local = BindLocal(f, "var n = actor.GetName();");

        Assert.Equal(Accessibility.Private, Assert.Single(actor.FieldsList).Modifiers.Accessibility);
        var method = Assert.Single(actor.MethodsList);
        Assert.Same(method, Assert.IsType<InvocationExpression>(local.Initializer).Method);
        Assert.Same(actor, method.DeclaringType);
        Assert.Same(f.Built.Type("String"), local.Local.Type);
    }

    [Fact]
    public void Construction_SelectsTheClonesOwnConstructor()
    {
        var f = new BindingFragments();
        var position = Position(f);
        var creation = Assert.IsType<NewExpression>(BindLocal(f, "var p = new Position(1, 2);").Initializer);

        Assert.NotNull(creation.Constructor);
        Assert.Same(position, creation.Constructor.DeclaringType);
        Assert.Same(Assert.Single(position.ConstructorsList), creation.Constructor);
        Assert.Equal(2, creation.Constructor.ParametersList.Count);
        Assert.All(creation.Constructor.ParametersList, p => Assert.Same(f.Built.Type("Int32"), p.Type));
        Assert.Same(position, creation.Type);
        Assert.Equal("Probe.Position", creation.Type.FullyQualifiedName);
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