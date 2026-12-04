using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StaticInitializationClosingTests
{
    [Theory]
    [InlineData("construction")]
    [InlineData("method")]
    [InlineData("field")]
    [InlineData("property")]
    [InlineData("instance")]
    public void ATriggerRecordsStaticInitializationWithItsReceiverClosing(string trigger)
    {
        var f = new BindingFragments();
        var owner = new ClassType("Outer<>", "Probe", f.Types, null, null);
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var cell = HandBuiltModel.Class("Cell<>");
        _ = DeclarationFragments.Parameter(cell, cell.Scope, "V");
        f.Register(owner);
        f.Register(cell);
        var slot = f.Built.Interner.GetOrCreateConstructedType(cell, [parameter]);
        var modifiers = DeclarationFragments.Public with { IsStatic = true };
        var constructor = new Constructor("Outer", owner, [], modifiers)
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope) { IsStatic = true },
        };
        owner.ConstructorsList.Add(constructor);
        var method = new Method("Touch", f.Built.Type("Void"), [], modifiers with { IsStatic = trigger != "instance" })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
        };
        owner.MethodsList.Add(method);
        owner.FieldsList.Add(new Field("Value", slot, OwnershipKind.Unrestricted, modifiers)
        {
            DeclaringType = owner,
            Scope = new MemberScope(owner.Scope),
            Initializer = OpenConstruction(),
        });
        owner.PropertiesList.Add(new Property("Property", slot, modifiers)
        {
            DeclaringType = owner,
            Scope = new MemberScope(owner.Scope),
            Getter = new PropertyAccessor { IsAuto = true },
            Initializer = OpenConstruction(),
        });
        MemberBinder.BindAll([owner], f.Builder);

        var argument = f.Built.Type("Int32");
        SyntaxNode at;
        if(trigger == "construction")
        {
            var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>();
            creation.Type = BindingFragments.Name("Outer");
            creation.TypeArgs = BindingFragments.TypeArguments("Int32");
            _ = Assert.IsType<NewExpression>(f.Bind(creation));
            at = creation;
        }
        else
        {
            at = HandBuiltModel.Node();
            var receiver = f.Built.Interner.GetOrCreateConstructedType(owner, [argument]);
            var target = trigger == "instance" ? f.Local("receiver", receiver) : new TypeReferenceExpression(at, receiver);
            var member = trigger switch
            {
                "field" => "Value",
                "property" => "Property",
                _ => "Touch",
            };
            var access = PostfixBinder.BindMemberAccess(at, target, member, f.Binding, f.Builder);
            if(trigger is "method" or "instance")
            {
                _ = Assert.IsType<InvocationExpression>(PostfixBinder.BindInvocation(at, access, null, null, f.Binding, f.Builder));
            }
            else
            {
                _ = Assert.IsType<MemberAccessExpression>(access);
            }
        }

        var registry = f.Built.Model.ConstructorConstraintClosures;
        var uses = registry.TypeClosings.Where(use => ReferenceEquals(use.Definition, cell)).ToList();
        Assert.Equal(2, uses.Count);
        Assert.All(uses, use =>
        {
            Assert.Same(owner.StaticInitializers, use.BoundIn!.Parent);
            Assert.Same(parameter, Assert.Single(use.Arguments));
        });

        var initializers = registry.MemberClosings.Where(closing => ReferenceEquals(closing.Target, owner.StaticInitializers)
            || ReferenceEquals(closing.Target, constructor.Scope)).ToList();
        if(trigger == "instance")
        {
            Assert.Empty(initializers);
            return;
        }

        Assert.Equal(2, initializers.Count);
        _ = Assert.Single(initializers, closing => ReferenceEquals(closing.Target, owner.StaticInitializers));
        _ = Assert.Single(initializers, closing => ReferenceEquals(closing.Target, constructor.Scope));
        Assert.All(initializers, closing =>
        {
            Assert.Same(at, closing.Node);
            Assert.Same(f.Scope, closing.BoundIn);
            Assert.Same(argument, closing.Substitution.Bindings[parameter]);
        });
    }

    private static UnresolvedExpression OpenConstruction()
    {
        var initialization = BindingFragments.At<ObjectCreationExpressionPrimaryNode>();
        initialization.Type = BindingFragments.Name("Cell");
        initialization.TypeArgs = BindingFragments.TypeArguments("T");
        return new UnresolvedExpression(BindingFragments.Expression(initialization));
    }
}