using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StaticInitializationClosingTests
{
    [Fact]
    public void StaticInitializersRecordOpenTypesInTheirDeclaration()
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

        var registry = f.Built.Model.ConstructorConstraintClosures;
        var uses = registry.TypeClosings.Where(use => ReferenceEquals(use.Definition, cell)).ToList();
        Assert.Equal(2, uses.Count);
        Assert.All(uses, use =>
        {
            Assert.Same(owner.StaticInitializers, use.BoundIn!.Parent);
            Assert.Same(parameter, Assert.Single(use.Arguments));
        });

        Assert.Empty(registry.MemberClosings);
    }

    private static UnresolvedExpression OpenConstruction()
    {
        var initialization = BindingFragments.At<ObjectCreationExpressionPrimaryNode>();
        initialization.Type = BindingFragments.Name("Cell");
        initialization.TypeArgs = BindingFragments.TypeArguments("T");
        return new UnresolvedExpression(BindingFragments.Expression(initialization));
    }
}