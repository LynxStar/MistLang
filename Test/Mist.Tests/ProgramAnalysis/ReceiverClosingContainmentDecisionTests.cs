using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReceiverClosingContainmentDecisionTests
{
    [Theory]
    [InlineData(false, SubstructuralDiscipline.Relevant)]
    [InlineData(false, SubstructuralDiscipline.None)]
    [InlineData(true, SubstructuralDiscipline.Relevant)]
    [InlineData(true, SubstructuralDiscipline.None)]
    public void AClosingChecksStorageReachedThroughStaticInitialization(bool inConstructor, SubstructuralDiscipline discipline)
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var stored = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        cell.FieldsList.Add(new Field("Stored", stored, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        var outer = HandBuiltModel.Class("Outer<>");
        var parameter = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var target = inConstructor ? (Scope)new MethodScope(outer.Scope) { IsStatic = true } : outer.StaticInitializers;
        var use = new TypeClosing(cell, [parameter], null, HandBuiltModel.Node(20), new BodyScope(target));
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        var at = HandBuiltModel.Node(40);
        var trigger = new MemberClosing(target, TypeSubstitution.ForParameters([parameter], [argument]), at);

        var findings = ClosedContainment.FindViolations([use], new TypeInterner(), [trigger]);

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
    [InlineData(SubstructuralDiscipline.Relevant)]
    [InlineData(SubstructuralDiscipline.None)]
    public void ConstructionChecksStorageReachedThroughAnInitializerCall(SubstructuralDiscipline discipline)
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var stored = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        cell.FieldsList.Add(new Field("Stored", stored, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        var outer = HandBuiltModel.Class("Outer<>");
        var parameter = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var make = DeclarationFragments.Method(outer, "Make", HandBuiltModel.Struct("Int32"));
        var use = new TypeClosing(cell, [parameter], null, HandBuiltModel.Node(20), new BodyScope(make.Scope));
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        var at = HandBuiltModel.Node(40);
        var construction = new MemberClosing(outer.InstanceInitializers, TypeSubstitution.ForParameters([parameter], [argument]), at);
        var call = new MemberClosing(make.Scope, TypeSubstitution.ForParameters([parameter], [parameter]), HandBuiltModel.Node(30),
            new BodyScope(outer.InstanceInitializers));

        var findings = ClosedContainment.FindViolations([use], new TypeInterner(), [construction, call]);

        if(discipline == SubstructuralDiscipline.None)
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

        var findings = ClosedContainment.FindViolations([use], new TypeInterner(), [call]);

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