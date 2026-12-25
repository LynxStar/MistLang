using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

public sealed class InheritedPackedStorageTests
{
    [Theory]
    [InlineData("reference", false)]
    [InlineData("reference", true)]
    [InlineData("owned", false)]
    [InlineData("open", false)]
    [Trait("Tier", "2")]
    public void AnInheritedEntryReceivesItsPackedRefusalAtItsOwnDeclaration(string kind, bool property)
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base");
        IMistType type = kind switch
        {
            "owned" => HandBuiltModel.OwnedStruct("Resource"),
            "open" => DeclarationFragments.Parameter(ancestor, ancestor.Scope, "T"),
            _ => HandBuiltModel.Class("Text"),
        };
        var member = Stored(ancestor, type, property);
        var owner = Derived(ancestor, packed: true);
        var entry = Assert.Single(PackedLayout.Entries(owner, owner.PackedRegions[0])).Entry;

        var diagnostics = built.Analyze(new PackedStorageAnalyzer(), types: [ancestor, owner]);

        var finding = Assert.Single(diagnostics);
        Assert.Equal("MIST0730", finding.Number.ToString());
        Assert.Equal(entry.Node.Span.Start, Assert.IsType<SourceRange>(finding.Location).Offset);
        Assert.Contains(entry.Name, finding.Message, StringComparison.Ordinal);
        Assert.Same(member, entry.Member);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void InheritedOpenStorageUsesTheDerivedConstraint(bool stampable)
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base<>");
        var parameter = DeclarationFragments.Parameter(ancestor, ancestor.Scope, "T");
        _ = Stored(ancestor, parameter, property: false);
        var owner = Derived(ancestor, packed: true);
        var carried = DeclarationFragments.Parameter(owner, owner.Scope, "U");
        if(stampable)
        {
            carried.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        }

        owner.BaseType = new ConstructedType(ancestor, [carried]);
        var errors = built.Analyze(new PackedStorageAnalyzer(), types: [ancestor, owner]);

        Assert.Equal(stampable ? 0 : 1, errors.Count);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AClosedBaseFieldIsJudgedAsItsSubstitutedType()
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base<>");
        var parameter = DeclarationFragments.Parameter(ancestor, ancestor.Scope, "T");
        _ = Stored(ancestor, parameter, property: false);
        var owner = Derived(ancestor, packed: true);
        owner.BaseType = new ConstructedType(ancestor, [Primitive("Int32")]);

        Assert.Empty(built.Analyze(new PackedStorageAnalyzer(), types: [ancestor, owner]));
        Assert.Equal(32, PackedLayout.Of(owner).Bits);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void AStampableClosingCannotIntroduceOwnershipBearingComponents(bool inherited)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct("Packet<>");
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var ancestor = HandBuiltModel.Struct("Base<>");
        var baseParameter = DeclarationFragments.Parameter(ancestor, ancestor.Scope, "U");
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        owner.PackedRegions.Add(region);
        if(inherited)
        {
            _ = Stored(ancestor, baseParameter, property: false);
            owner.BaseType = new ConstructedType(ancestor, [parameter]);
        }
        else
        {
            region.Entries.Add(new PackedEntry(Stored(owner, parameter, property: false), 0, HandBuiltModel.Node(10)));
        }

        var resource = HandBuiltModel.OwnedStruct("Resource");
        built.Model.ConstructorConstraintClosures.RecordType(owner, [resource], HandBuiltModel.Node(20));

        var diagnostic = Assert.Single(built.Analyze(new PackedStorageAnalyzer(), types: [ancestor, owner]));

        Assert.Contains("Resource", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("ownership", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [Trait("Tier", "1")]
    public void TheReceiverDecidesWhetherAnOrdinaryInheritedMemberIsPacked(bool packed, bool property)
    {
        var ancestor = HandBuiltModel.Struct("Base");
        var member = Stored(ancestor, Primitive("Byte"), property);
        var owner = Derived(ancestor, packed);
        var access = Access(owner, member);

        Assert.Same(packed && !property ? access : null, PackedComponents.Root(access));
        Assert.Same(packed ? access : null, PackedComponents.Written(access));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void InheritedNestedStorageKeepsItsRootAndReferenceRules(bool packed)
    {
        var ancestor = HandBuiltModel.Struct("Base");
        var inner = HandBuiltModel.Struct("Inner");
        var member = Stored(ancestor, inner, property: false);
        var owner = Derived(ancestor, packed);
        var access = Access(owner, member);
        var nested = new MemberAccessExpression(HandBuiltModel.Node(), access, "Value", Primitive("Byte"),
            member: new FieldResult(new Field("Value", Primitive("Byte"), default, default) { DeclaringType = inner }, inner, []));

        Assert.Same(packed ? access : null, PackedComponents.Root(nested));
        Assert.Null(StorageLocations.NotAssignable(nested));
        Assert.Equal(packed, StorageLocations.NotALocation(nested)?.Contains("packed field", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "1")]
    public void StaticAndComputedMembersAreNotPackedComponents(bool property)
    {
        var ancestor = HandBuiltModel.Struct("Base");
        var member = property ? (object)new Property("Computed", Primitive("Byte"), default) { DeclaringType = ancestor }
            : new Field("Shared", Primitive("Byte"), default, new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var owner = Derived(ancestor, packed: true);

        Assert.Null(PackedComponents.Root(Access(owner, member)));
    }

    internal static object Stored(StructType owner, IMistType type, bool property)
    {
        if(property)
        {
            var member = new Property("Value", type, default)
            {
                DeclaringType = owner,
                DeclarationNode = HandBuiltModel.Node(10),
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            };
            owner.PropertiesList.Add(member);
            return member;
        }

        var field = new Field("Value", type, default, default) { DeclaringType = owner, DeclarationNode = HandBuiltModel.Node(10) };
        owner.FieldsList.Add(field);
        return field;
    }

    internal static StructType Derived(MistType ancestor, bool packed)
    {
        var owner = HandBuiltModel.Struct("Child");
        owner.BaseType = ancestor;
        if(packed)
        {
            owner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        }

        return owner;
    }

    internal static MemberAccessExpression Access(StructType owner, object member)
    {
        return Access(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", owner)), member);
    }

    internal static MemberAccessExpression Access(Expression receiver, object member)
    {
        return member is Property property
            ? new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, property.DeclaringType!, []))
            : new MemberAccessExpression(HandBuiltModel.Node(), receiver, ((Field)member).Name, ((Field)member).Type, member: new FieldResult((Field)member, ((Field)member).DeclaringType!, []));
    }

    private static StructType Primitive(string name)
    {
        return new StructType(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
    }
}