using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

public sealed class PackedGroupAnalyzerTests
{
    private readonly PackedFragments f = new();

    private readonly DeclarationFragments fragment = new();

    [Fact]
    [Trait("Tier", "1")]
    public void AGroupInAStructThatFollowsEveryRuleIsNotRefused()
    {
        var owner = PackedFragments.Holder();
        var group = f.Group(owner, "UInt16");
        _ = PackedFragments.Add(group, "Enabled", f.Bool);
        _ = PackedFragments.Add(group, "State", f.Mode, 2);

        Assert.Empty(PackedGroupAnalyzer.Refusals(owner, group));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AGroupInAClassIsRefusedAtTheGroup()
    {
        var owner = HandBuiltModel.Class("Holder");
        var group = PackedFragments.Group(owner, f.Of("Int32"));
        _ = PackedFragments.Add(group, "A", f.Bool);

        var refusal = Assert.Single(PackedGroupAnalyzer.Refusals(owner, group));

        Assert.Same(ProgramAnalysisDiagnostics.PackedGroupOutsideStruct, refusal.Descriptor);
        Assert.Null(refusal.Entry);
        Assert.False(refusal.AtStorage);
        Assert.Equal("Holder", Assert.IsType<TypeValue>(Assert.Single(refusal.Values)).Spelling);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AGroupInAReadonlyStructIsRefusedAtTheGroup()
    {
        var owner = PackedFragments.Holder("Fixed");
        owner.Modifiers = owner.Modifiers with { IsReadonly = true };
        var group = f.Group(owner, "Int32");
        _ = PackedFragments.Add(group, "A", f.Bool);

        var refusal = Assert.Single(PackedGroupAnalyzer.Refusals(owner, group));

        Assert.Same(ProgramAnalysisDiagnostics.PackedGroupInReadonlyStruct, refusal.Descriptor);
        Assert.Null(refusal.Entry);
        Assert.Equal("Fixed", Assert.IsType<TypeValue>(Assert.Single(refusal.Values)).Spelling);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("static")]
    [InlineData("readonly")]
    [InlineData("owned")]
    [InlineData("pure")]
    public void EachModifierAPackedFieldCannotTakeIsRefusedAtTheField(string modifier)
    {
        var owner = PackedFragments.Holder();
        var group = f.Group(owner, "Int32");
        _ = PackedFragments.Add(group, "Plain", f.Bool);
        _ = PackedFragments.Add(group, "Count", f.Bool);
        group.Entries[1].Refused.Add(modifier);
        group.Entries[1].Refused.Add("local");

        var refusals = PackedGroupAnalyzer.Refusals(owner, group).ToList();

        Assert.Equal([ProgramAnalysisDiagnostics.PackedFieldModifier, ProgramAnalysisDiagnostics.PackedFieldModifier], refusals.Select(refusal => refusal.Descriptor));
        Assert.All(refusals, refusal => Assert.Same(group.Entries[1], refusal.Entry));
        Assert.Equal([[new NameValue("Count"), new TextValue(modifier)], [new NameValue("Count"), new TextValue("local")]], refusals.Select(refusal => refusal.Values.ToArray()));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void WhatTheLayoutRefusesIsRefusedAfterWhatTheDeclarationRefuses()
    {
        var owner = HandBuiltModel.Class("Holder");
        var group = PackedFragments.Group(owner, f.Of("Byte"));
        _ = PackedFragments.Add(group, "Name", f.Of("String"));
        _ = group.Reserve(9);

        Assert.Equal(
            [ProgramAnalysisDiagnostics.PackedGroupOutsideStruct, ProgramAnalysisDiagnostics.PackedFieldNoFixedWidth, ProgramAnalysisDiagnostics.PackedGroupDoesNotFit],
            PackedGroupAnalyzer.Refusals(owner, group).Select(refusal => refusal.Descriptor));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EachRefusalIsReportedOnceAtItsEntryItsStorageOrItsGroupWithItsText()
    {
        var owner = fragment.Struct("Sample");
        var group = f.Group(owner, "Double", offset: 10);
        _ = PackedFragments.Add(group, "Name", f.Of("String"), offset: 30);
        _ = PackedFragments.Add(group, "State", f.Mode, offset: 50);
        var holder = fragment.Class("Holder");
        _ = PackedFragments.Add(PackedFragments.Group(holder, f.Of("Byte"), offset: 70), "A", f.Bool, offset: 90);

        var findings = fragment.Run(new PackedGroupAnalyzer());

        Assert.Equal(
            [
                ("MIST0734", 18, "'double' cannot hold a packed group. Its storage is one of byte, sbyte, ushort, short, uint, int, ulong or long."),
                ("MIST0736", 31, "Packed field 'Name' has type 'string', which has no fixed number of bits. A packed field is a bool, a whole number, a whole number with a range, or an enum of whole numbers declared in Mist."),
                ("MIST0737", 51, "Packed field 'State' has type 'Mode', which needs 2 bits today and may grow. Write its width: 'Mode State : 2;'."),
                ("MIST0732", 71, "A packed group belongs in a struct, and 'Holder' is a class."),
            ],
            findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column, finding.Message)));
        Assert.All(findings, finding =>
        {
            Assert.Equal(DiagnosticSeverity.Error, finding.Severity);
            Assert.Equal("packed-groups", finding.AnalyzerName);
        });
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheRemainingRefusalsReadAsTheSpecificationShowsThem()
    {
        var owner = fragment.Struct("Sample");
        var fixedOwner = fragment.Struct("Fixed");
        fixedOwner.Modifiers = fixedOwner.Modifiers with { IsReadonly = true };
        var bare = f.Enum("Bare", ("One", 0, false), ("Two", 1, false));
        var group = f.Group(owner, "Byte", offset: 10);
        _ = PackedFragments.Add(group, "Count", f.Int, 4, offset: 20);
        _ = PackedFragments.Add(group, "Which", bare, 1, offset: 30);
        _ = PackedFragments.Add(group, "Flag", f.Bool, 0, offset: 40);
        _ = PackedFragments.Add(group, "Computed", f.Bool, null, new BinaryExpression(HandBuiltModel.Node(), f.H.Literal(true), BinaryOperatorKind.LogicalAnd, f.H.Literal(true), f.Bool), offset: 50);
        _ = PackedFragments.Add(group, "Last", f.Range(0, 7, "Priority"), 3, offset: 60);
        group.Entries[4].Refused.Add("static");
        _ = PackedFragments.Add(f.Group(fixedOwner, "Byte", offset: 80), "A", f.Bool, offset: 90);

        var findings = fragment.Run(new PackedGroupAnalyzer());

        Assert.Equal(
            [
                ("MIST0735", 61, "Packed field 'Last' cannot be 'static'. A packed field takes 'public', 'private', 'protected' or 'internal' and no other modifier."),
                ("MIST0738", 21, "Packed field 'Count' is written as 4 bits and its type 'int' needs 32."),
                ("MIST0741", 31, "Packed field 'Which' has no default: its type 'Bare' marks no member 'default'. Give it an initializer, such as 'Bare Which : 1 = Bare.One;'."),
                ("MIST0739", 41, "The number of bits of packed field 'Flag' must be a whole number from 1 to 64."),
                ("MIST0742", 51, "The initializer of packed field 'Computed' must be a literal, a negated literal or an enum member."),
                ("MIST0740", 61, "This packed group needs 10 bits and 'byte' has 8. 'Last' would take bits 7 to 9."),
                ("MIST0733", 81, "A packed group cannot be in readonly struct 'Fixed'. A packed field is written by storing its whole group, and a readonly struct stores nothing after it is made."),
            ],
            findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column, finding.Message)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStructInheritsTheGroupsOfEveryStructAboveItNearestFirst()
    {
        var root = PackedFragments.Holder("Root");
        var middle = PackedFragments.Holder("Middle");
        var leaf = PackedFragments.Holder("Leaf");
        middle.BaseType = root;
        leaf.BaseType = middle;
        var far = f.Group(root, "Byte");
        var near = f.Group(middle, "Byte");
        _ = f.Group(leaf, "Byte");

        Assert.Equal([near, far], PackedGroups.Inherited(leaf));
        Assert.Equal([far], PackedGroups.Inherited(middle));
        Assert.Empty(PackedGroups.Inherited(root));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AReadonlyStructThatInheritsAGroupIsRefusedAtTheStruct(bool isReadonly, bool inherits, bool refused)
    {
        var root = fragment.Struct("Root");
        var leaf = fragment.Struct("Leaf");
        leaf.Modifiers = leaf.Modifiers with { IsReadonly = isReadonly };
        leaf.BaseType = root;
        if(inherits)
        {
            _ = PackedFragments.Add(f.Group(root, "Byte"), "A", f.Bool);
        }

        var findings = fragment.Run(new PackedGroupAnalyzer());

        Assert.Equal(refused ? ["A packed group cannot be in readonly struct 'Leaf'. A packed field is written by storing its whole group, and a readonly struct stores nothing after it is made."] : [],
            findings.Select(finding => finding.Message));
        Assert.All(findings, finding => Assert.Equal(("MIST0733", DiagnosticHelper.ResolveLocation(leaf.DeclarationNode!).Location), (finding.Number.Value, finding.Location)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AReferenceToAPackedFieldIsNotAStorageLocationAndSaysWhy(bool onThis)
    {
        var owner = PackedFragments.Holder();
        var group = f.Group(owner, "Byte");
        var enabled = PackedFragments.Add(group, "Enabled", f.Bool);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new ProgramModel.Model.LocalVariable("d", owner));
        Expression read = onThis
            ? new PropertyReferenceExpression(HandBuiltModel.Node(), enabled)
            : new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Enabled", f.Bool, member: new PropertyResult(enabled, owner, []));

        Assert.Equal("packed field 'Enabled', which shares its storage with the other fields of its group", StorageLocations.NotALocation(read));
        Assert.Null(StorageLocations.NotALocation(receiver));
        Assert.Null(StorageLocations.NotAssignable(read));
        Assert.Equal("packed field 'Enabled', which shares its storage with the other fields of its group", PackedGroups.AsPlace(enabled));
    }
}