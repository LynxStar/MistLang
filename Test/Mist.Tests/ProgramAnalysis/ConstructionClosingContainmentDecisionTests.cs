using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConstructionClosingContainmentDecisionTests
{
    [Theory]
    [InlineData("parameterless", true)]
    [InlineData("parameterized", true)]
    [InlineData("static", true)]
    [InlineData("initializer", true)]
    [InlineData("default", true)]
    [InlineData("default-storage", true)]
    [InlineData("unselected-overload", true)]
    [InlineData("ordinary-argument", false)]
    public void AClosedTypeJudgesEveryDeclarationScope(string kind, bool refused)
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var stored = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        cell.FieldsList.Add(new Field("Stored", stored, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        var outer = HandBuiltModel.Class("Outer<>");
        var parameter = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var integer = HandBuiltModel.Struct("Int32");
        var text = HandBuiltModel.Class("String");
        IReadOnlyList<IMistType>? signature = kind switch
        {
            "default" or "default-storage" => null,
            "parameterless" or "static" => [],
            _ => [integer],
        };

        Scope target;
        if(kind == "default")
        {
            outer.DefaultBlock = new DefaultBlock([], new DefaultBlockDeclarationNode());
            _ = AddConstructor(outer, [text]);
            target = outer.DefaultInitializers;
        }
        else if(kind is "static" or "default-storage")
        {
            target = AddConstructor(outer, [], isStatic: true);
        }
        else if(kind == "initializer")
        {
            _ = AddConstructor(outer, [integer]);
            outer.FieldsList.Add(new Field("Count", integer, OwnershipKind.Unrestricted, default)
            {
                DeclaringType = outer,
                Initializer = HandBuiltModel.Literal(integer, 1L),
            });
            target = outer.InstanceInitializers;
        }
        else
        {
            _ = AddConstructor(outer, [text]);
            var selected = AddConstructor(outer, signature ?? []);
            target = kind == "unselected-overload" ? outer.ConstructorsList[0].Scope! : selected;
        }

        var use = new TypeClosing(cell, [parameter], null, HandBuiltModel.Node(20), new BodyScope(target));
        var factory = DeclarationFragments.Method(HandBuiltModel.Class("Factories"), "Make", outer);
        var product = DeclarationFragments.Parameter(factory, factory.Scope!, "Product");
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        IMistType argument = kind == "ordinary-argument" ? integer : resource;
        var at = HandBuiltModel.Node(40);
        IMistType constructed = new ConstructedType(outer, [argument]);
        if(kind == "default-storage")
        {
            var holder = HandBuiltModel.Class("Holder<>");
            var slot = DeclarationFragments.Parameter(holder, holder.Scope, "T");
            holder.FieldsList.Add(new Field("Value", slot, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
            constructed = new ConstructedType(holder, [constructed]);
        }

        var closing = new MemberClosing(factory.Scope!, TypeSubstitution.ForParameters([product], [constructed]), at);

        var findings = ClosingFragments.FindViolations([use], new TypeInterner(), [closing]);

        if(!refused)
        {
            Assert.Empty(findings);
            return;
        }

        var (node, violation) = Assert.Single(findings);
        Assert.Same(at, node);
        Assert.Same(cell, violation.Container.Definition);
        Assert.Same(argument, Assert.Single(violation.Container.TypeArguments));
        Assert.Equal("Stored", violation.Slot);
    }

    private static Scope AddConstructor(ConcreteType owner, IReadOnlyList<IMistType> parameters, bool isStatic = false)
    {
        var scope = new MethodScope(owner.Scope) { IsStatic = isStatic };
        owner.ConstructorsList.Add(new Constructor("Outer", owner, parameters.Select((type, index) => new Parameter($"p{index}", type)).ToList(),
            DeclarationFragments.Public with { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Scope = scope,
        });
        return scope;
    }
}