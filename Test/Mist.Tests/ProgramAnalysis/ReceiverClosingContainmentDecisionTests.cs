using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReceiverClosingContainmentDecisionTests
{
    [Theory]
    [InlineData(false, SubstructuralDiscipline.Relevant)]
    [InlineData(false, SubstructuralDiscipline.None)]
    [InlineData(true, SubstructuralDiscipline.Relevant)]
    [InlineData(true, SubstructuralDiscipline.None)]
    public void AClosingChecksStorageReachedThroughAnInitializer(bool isStatic, SubstructuralDiscipline discipline)
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var stored = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        cell.FieldsList.Add(new Field("Stored", stored, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        var outer = HandBuiltModel.Class("Outer<>");
        var parameter = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var use = new TypeClosing(cell, [parameter], null, HandBuiltModel.Node(20),
            new BodyScope(isStatic ? outer.StaticInitializers : outer.InstanceInitializers));
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        var at = HandBuiltModel.Node(40);

        var findings = ClosingFragments.FindViolations([use, new TypeClosing(outer, [argument], null, at, null)], new TypeInterner());

        if(discipline == SubstructuralDiscipline.None)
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

    [Theory]
    [InlineData(SubstructuralDiscipline.Relevant, true)]
    [InlineData(SubstructuralDiscipline.None, true)]
    [InlineData(SubstructuralDiscipline.Relevant, false)]
    public void ConstructionChecksStorageReachedThroughAnInitializerCall(SubstructuralDiscipline discipline, bool calls)
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var stored = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        cell.FieldsList.Add(new Field("Stored", stored, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        var outer = HandBuiltModel.Class("Outer<>");
        var parameter = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var make = DeclarationFragments.Method(outer, "Make", HandBuiltModel.Struct("Int32"));
        var own = DeclarationFragments.Parameter(make, make.Scope, "U");
        var use = new TypeClosing(cell, [own], null, HandBuiltModel.Node(20), new BodyScope(make.Scope));
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        var at = HandBuiltModel.Node(40);
        var call = new MemberClosing(make.Scope, TypeSubstitution.ForParameters([parameter, own], [parameter, parameter]), HandBuiltModel.Node(30),
            new BodyScope(outer.InstanceInitializers));

        var findings = ClosingFragments.FindViolations([use, new TypeClosing(outer, [argument], null, at, null)], new TypeInterner(), calls ? [call] : []);

        if(discipline == SubstructuralDiscipline.None || !calls)
        {
            Assert.Empty(findings);
            return;
        }

        var (node, violation) = Assert.Single(findings);
        Assert.Same(at, node);
        Assert.Same(cell, violation.Container.Definition);
        Assert.Equal("Stored", violation.Slot);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Relevant)]
    [InlineData(SubstructuralDiscipline.None)]
    public void AReceiverClosingChecksTheStorageNamedByItsMember(SubstructuralDiscipline discipline)
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var stored = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        cell.FieldsList.Add(new Field("Stored", stored, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        var outer = HandBuiltModel.Class("Outer<>");
        var parameter = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var store = DeclarationFragments.Method(outer, "Store", HandBuiltModel.Struct("Void"));
        var body = new BodyScope(store.Scope);
        var use = new TypeClosing(cell, [parameter], null, HandBuiltModel.Node(20), body);
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        var at = HandBuiltModel.Node(40);
        var closed = new ConstructedType(outer, [argument]);
        var call = new MemberClosing(store.Scope, TypeSubstitution.ForReceiver(closed), at);

        var findings = ClosingFragments.FindViolations([use], new TypeInterner(), [call]);

        if(discipline == SubstructuralDiscipline.None)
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
}