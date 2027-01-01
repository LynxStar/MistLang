using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

public sealed class ConstructedStampabilityTests
{
    [Trait("Tier", "1")]
    [Fact]
    public void ConcretePrimitiveStorageIsInferredStampable()
    {
        var concrete = Struct("Concrete");
        AddField(concrete, "item", Primitive());

        Assert.True(Stampability.IsStampable(concrete));
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosedGenericStorageUsesTheActualArgument(bool referenceArgument)
    {
        var box = Box();
        var argument = referenceArgument ? (IMistType)Reference() : Primitive();
        var closed = new ConstructedType(box, [argument]);

        Assert.Equal(!referenceArgument, Stampability.IsStampable(closed));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void ClosedReferenceStorageReportsTheSubstitutedType()
    {
        var closed = new ConstructedType(Box(), [Reference()]);

        var reason = Stampability.WhyNotStampable(closed);

        Assert.NotNull(reason);
        Assert.Contains("Owner", reason, StringComparison.Ordinal);
    }

    [Trait("Tier", "1")]
    [Fact]
    public void UnusedReferenceArgumentsDoNotAffectStampability()
    {
        var marker = Generic("Marker<>");
        AddField(marker, "item", Primitive());

        Assert.True(Stampability.IsStampable(new ConstructedType(marker, [Reference()])));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void UnconstrainedOpenStorageIsNotStampable()
    {
        Assert.False(Stampability.IsStampable(Box()));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void StampableConstraintProvesOpenInstanceStorage()
    {
        var box = Box();
        var parameter = box.TypeParametersList[0];
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));

        Assert.True(Stampability.IsStampable(parameter));
        Assert.True(Stampability.IsStampable(box));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void StampableArgumentConstraintProvesAConstructedOpenType()
    {
        var scope = Generic("Scope<>");
        var parameter = scope.TypeParametersList[0];
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));

        Assert.True(Stampability.IsStampable(new ConstructedType(Box(), [parameter])));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void DeclarationConstraintsDoNotReplaceTheActualClosedArgument()
    {
        var box = Box();
        box.TypeParametersList[0].ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));

        Assert.False(Stampability.IsStampable(new ConstructedType(box, [Reference()])));
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StampableConstraintDoesNotTurnAValueOrPackParameterIntoAnElementType(bool pack)
    {
        var parameter = Generic("Scope<>").TypeParametersList[0];
        parameter.IsDependent = !pack;
        parameter.PackKind = pack ? TypePackKind.Unbracketed : TypePackKind.None;
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));

        Assert.False(Stampability.IsStampable(parameter));
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData(TypeParameterConstraintKind.Struct)]
    [InlineData(TypeParameterConstraintKind.Default)]
    [InlineData(TypeParameterConstraintKind.Readonly)]
    public void OtherKeywordConstraintsDoNotProveStampability(TypeParameterConstraintKind kind)
    {
        var box = Box();
        box.TypeParametersList[0].ConstraintsList.Add(new KeywordConstraint(kind));

        Assert.False(Stampability.IsStampable(box));
        Assert.False(Stampability.IsStampable(box.TypeParametersList[0]));
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(20)]
    public void FiniteNestedInstancesOfTheSameDefinitionRemainStampable(int depth)
    {
        var box = Box();
        IMistType nested = Primitive();
        for(var i = 0; i < depth; i++)
        {
            nested = new ConstructedType(box, [nested]);
        }

        Assert.True(Stampability.IsStampable(nested));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void FiniteNestedInstancesStillInspectTheirInnermostStorage()
    {
        var box = Box();
        var nested = new ConstructedType(box, [new ConstructedType(box, [Reference()])]);

        Assert.False(Stampability.IsStampable(nested));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void FiniteNestingThroughATupleRemainsStampable()
    {
        var box = Box();
        var inner = new ConstructedType(box, [Primitive()]);
        var nested = new ConstructedType(box, [new TupleType([inner, Primitive()])]);

        Assert.True(Stampability.IsStampable(nested));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void RepeatedClosedStorageIsNotStampable()
    {
        var loop = Generic("Loop<>");
        AddField(loop, "next", new ConstructedType(loop, [loop.TypeParametersList[0]]));

        Assert.False(Stampability.IsStampable(new ConstructedType(loop, [Primitive()])));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void ExpandingGenericStorageTerminatesAsNonStampable()
    {
        var loop = Generic("Loop<>");
        var nested = new ConstructedType(Box(), [loop.TypeParametersList[0]]);
        AddField(loop, "next", new ConstructedType(loop, [nested]));

        Assert.False(Stampability.IsStampable(new ConstructedType(loop, [Primitive()])));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void MutuallyExpandingGenericStorageTerminatesAsNonStampable()
    {
        var first = Generic("First<>");
        var second = Generic("Second<>");
        AddField(first, "next", new ConstructedType(second, [first.TypeParametersList[0]]));
        AddField(second, "next", new ConstructedType(first, [new ConstructedType(Box(), [second.TypeParametersList[0]])]));

        Assert.False(Stampability.IsStampable(new ConstructedType(first, [Primitive()])));
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericBaseStorageComposesSubstitutionsThroughEveryLevel(bool referenceArgument)
    {
        var ancestor = Box();
        var middle = Generic("Middle<>");
        middle.BaseType = new ConstructedType(ancestor, [middle.TypeParametersList[0]]);
        var derived = Generic("Derived<>");
        derived.BaseType = new ConstructedType(middle, [derived.TypeParametersList[0]]);
        var argument = referenceArgument ? (IMistType)Reference() : Primitive();

        Assert.Equal(!referenceArgument, Stampability.IsStampable(new ConstructedType(derived, [argument])));
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedStorageUsesTheEnclosingInstantiation(bool referenceArgument)
    {
        var outer = Generic("Outer<>");
        var inner = new StructType("Inner", "Probe", outer.Scope, outer, null);
        AddField(inner, "item", outer.TypeParametersList[0]);
        var argument = referenceArgument ? (IMistType)Reference() : Primitive();
        var enclosing = new ConstructedType(outer, [argument]);

        Assert.Equal(!referenceArgument, Stampability.IsStampable(new ConstructedType(inner, [], enclosing)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AStructSlotMustHaveAValueForStamping(bool enclosed, bool unknown)
    {
        var domain = Primitive();
        var holder = Struct("Holder<>");
        holder.TypeParametersList.Add(new TypeParameter("N", 0, holder.Scope, holder) { IsDependent = true, Domain = domain });
        var closing = new ConstructedType(holder, [unknown ? UnknownType.Instance : new LiftedType(domain, 4L)]);
        var inner = new StructType("Inner", "Probe", holder.Scope, holder, null);
        var element = enclosed ? new ConstructedType(inner, [], closing) : closing;

        Assert.Equal(unknown ? "its slot 'N' is unknown, which names no single value" : null, Stampability.WhyNotStampable(element));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("tuple", false)]
    [InlineData("tuple", true)]
    [InlineData("field", false)]
    [InlineData("field", true)]
    [InlineData("alias", false)]
    [InlineData("alias", true)]
    [InlineData("derived", false)]
    [InlineData("derived", true)]
    [InlineData("second slot", false)]
    [InlineData("second slot", true)]
    public void AStructSlotWithoutAValueIsFoundWhereverTheElementHoldsIt(string form, bool unknown)
    {
        var domain = Primitive();
        var holder = Struct("Holder<>");
        holder.TypeParametersList.Add(new TypeParameter("N", 0, holder.Scope, holder) { IsDependent = true, Domain = domain });
        IMistType argument = unknown ? UnknownType.Instance : new LiftedType(domain, 4L);
        var closing = new ConstructedType(holder, [argument]);
        var derived = Struct("Derived<>");
        derived.TypeParametersList.Add(new TypeParameter("N", 0, derived.Scope, derived) { IsDependent = true, Domain = domain });
        derived.BaseType = new ConstructedType(holder, [derived.TypeParametersList[0]]);
        var pair = Struct("Pair<,>");
        pair.TypeParametersList.Add(new TypeParameter("A", 0, pair.Scope, pair) { IsDependent = true, Domain = domain });
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = domain });
        IMistType element = form switch
        {
            "tuple" => new TupleType([closing, domain]),
            "field" => new ConstructedType(Box(), [closing]),
            "alias" => new TypeAlias("Elem", "Probe", null, null, null!) { AliasedType = closing },
            "derived" => new ConstructedType(derived, [argument]),
            _ => new ConstructedType(pair, [new LiftedType(domain, 4L), argument]),
        };

        Assert.Equal(!unknown, Stampability.IsStampable(element));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void ClosedGenericTupleStorageIsStampable()
    {
        var box = Generic("TupleBox<>");
        AddField(box, "item", new TupleType([box.TypeParametersList[0], Primitive()]));

        Assert.True(Stampability.IsStampable(new ConstructedType(box, [Primitive()])));
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NamedTupleStorageHasTheSameVerdictAsAnUnnamedTuple(bool referenceArgument)
    {
        var argument = referenceArgument ? (IMistType)Reference() : Primitive();
        var tuple = new NamedTupleType(new TupleType([Primitive(), argument]), ["first", "second"]);

        Assert.Equal(!referenceArgument, Stampability.IsStampable(tuple));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void AliasesPreserveClosedGenericStampability()
    {
        var alias = new TypeAlias("ClosedBox", "Probe", null, null, null!)
        {
            AliasedType = new ConstructedType(Box(), [Primitive()]),
        };

        Assert.True(Stampability.IsStampable(alias));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void ConstructedAliasesSubstituteTheirOwnParameters()
    {
        var alias = new TypeAlias("Alias<>", "Probe", null, null, null!);
        var parameter = new TypeParameter("T", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(parameter);
        alias.AliasedType = new ConstructedType(Box(), [parameter]);

        Assert.True(Stampability.IsStampable(new ConstructedType(alias, [Primitive()])));
        Assert.False(Stampability.IsStampable(new ConstructedType(alias, [Reference()])));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void AliasCyclesTerminateAsNonStampable()
    {
        var first = new TypeAlias("First", "Probe", null, null, null!);
        var second = new TypeAlias("Second", "Probe", null, null, null!) { AliasedType = first };
        first.AliasedType = second;

        Assert.False(Stampability.IsStampable(first));
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutoPropertyStorageParticipatesInStampability(bool referenceArgument)
    {
        var box = Generic("PropertyBox<>");
        box.PropertiesList.Add(new Property("Item", box.TypeParametersList[0], new MemberModifiers())
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
            DeclaringType = box,
        });
        var argument = referenceArgument ? (IMistType)Reference() : Primitive();

        Assert.Equal(!referenceArgument, Stampability.IsStampable(new ConstructedType(box, [argument])));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void ComputedReferencePropertyDoesNotAddInstanceStorage()
    {
        var concrete = Struct("Computed");
        concrete.PropertiesList.Add(new Property("Item", Reference(), new MemberModifiers())
        {
            Getter = new PropertyAccessor { Body = new Block(null!) },
            DeclaringType = concrete,
        });

        Assert.True(Stampability.IsStampable(concrete));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void ExplicitBackingFieldStorageParticipatesInStampability()
    {
        var concrete = Struct("ExplicitStorage");
        concrete.PropertiesList.Add(new Property("Item", Reference(), new MemberModifiers())
        {
            Getter = new PropertyAccessor { Body = new Block(null!) },
            UsesBackingField = true,
            DeclaringType = concrete,
        });

        Assert.False(Stampability.IsStampable(concrete));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void StaticAutoPropertyDoesNotAddInstanceStorage()
    {
        var concrete = Struct("Static");
        concrete.PropertiesList.Add(new Property("Item", Reference(), new MemberModifiers { IsStatic = true })
        {
            Getter = new PropertyAccessor { IsAuto = true },
            DeclaringType = concrete,
        });

        Assert.True(Stampability.IsStampable(concrete));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void InheritedAutoPropertyStorageIsInspected()
    {
        var ancestor = Struct("Ancestor");
        ancestor.PropertiesList.Add(new Property("Item", Reference(), new MemberModifiers())
        {
            Getter = new PropertyAccessor { IsAuto = true },
            DeclaringType = ancestor,
        });
        var derived = Struct("Derived");
        derived.BaseType = ancestor;

        Assert.False(Stampability.IsStampable(derived));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void ClosedRefStructsRemainNonStampable()
    {
        var box = Box();
        box.Modifiers = new MemberModifiers { IsRef = true };

        Assert.False(Stampability.IsStampable(new ConstructedType(box, [Primitive()])));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(1)]
    [InlineData(2)]
    public void RepeatedClosingReachedThroughArgumentStorageIsNotACycle(int depth)
    {
        var box = Box();
        IMistType argument = new ConstructedType(box, [Primitive()]);
        for(var i = 0; i < depth; i++)
        {
            var middle = Struct($"Middle{i}");
            AddField(middle, "Value", argument);
            argument = middle;
        }

        Assert.True(Stampability.IsStampable(new ConstructedType(box, [argument])));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AVariadicTupleNewtypeIsStampableExactlyWhenItsElementsAre(bool stampable)
    {
        var row = new TupleNewtype("Row<>", "Probe", null, null);
        var pack = new TypeParameter("Ts", 0, row.Scope, row) { PackKind = TypePackKind.Unbracketed };
        row.TypeParametersList.Add(pack);
        row.Shape = new TupleType([new SpreadType(pack)]);
        IMistType second = stampable ? Primitive() : new ClassType("Reference", "Probe", null, null, null);
        var closed = new ConstructedType(row, [new LiftedType(Primitive(), new TypePackValue([Primitive(), second]))]);
        if(stampable)
        {
            pack.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        }

        Assert.Equal(stampable, Stampability.IsStampable(closed));
        Assert.Equal(stampable, Stampability.IsStampable(row));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void RecursiveArgumentStorageDoesNotProveARepeatedClosing(bool growing)
    {
        var box = Box();
        var middle = Generic("Middle<>");
        IMistType argument = middle.TypeParametersList[0];
        if(growing)
        {
            argument = new ConstructedType(Box(), [argument]);
        }

        AddField(middle, "Next", new ConstructedType(box, [new ConstructedType(middle, [argument])]));

        Assert.False(Stampability.IsStampable(new ConstructedType(box, [new ConstructedType(middle, [Primitive()])])));
    }

    private static StructType Struct(string name)
    {
        return new StructType(name, "Probe", null, null, null);
    }

    private static StructType Generic(string name)
    {
        var type = Struct(name);
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        return type;
    }

    private static StructType Box()
    {
        var type = Generic("Box<>");
        AddField(type, "item", type.TypeParametersList[0]);
        return type;
    }

    private static StructType Primitive()
    {
        return new StructType("Int32", "Standard", null, null, null)
        {
            Modifiers = new MemberModifiers { IsIntrinsic = true },
        };
    }

    private static ClassType Reference()
    {
        return new ClassType("Owner", "Probe", null, null, null);
    }

    private static void AddField(StructType type, string name, IMistType fieldType)
    {
        type.FieldsList.Add(new Field(name, fieldType, OwnershipKind.Unrestricted, new MemberModifiers())
        {
            DeclaringType = type,
        });
    }
}