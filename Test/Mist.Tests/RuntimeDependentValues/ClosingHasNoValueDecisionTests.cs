using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A closing written with a refinement names no single value of its slot (runtime-dependent-values Requirements 1 and
/// 10.4, design <em>The refinement meaning</em>): nothing creates or defaults it, no static field or auto-property is
/// reached through it, a struct closing of it is neither defaultable nor stampable, and a struct with a field of it
/// has a default only where the field has an initializer. A literal or a capture names one value and keeps all of it.
/// </summary>
[Trait("Tier", "1")]
public sealed class ClosingHasNoValueDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType counter;
    private readonly StructType tag;
    private readonly IMistType refinement;
    private readonly SlotCapture capture;

    public ClosingHasNoValueDecisionTests()
    {
        counter = HandBuiltSlots.Generic(HandBuiltModel.Class("Counter<>"), "N", slots.ZeroOrPositive);
        tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.ZeroOrPositive);
        refinement = slots.Refinements.Built.Interner.GetOrCreateRefinement(
            slots.Int, slots.Refinements.Between(slots.Int, 11L, 29L, "Range"), slots.ZeroOrPositive);
        capture = slots.Capture(new LocalVariable("x", slots.Int));
    }

    private static Property Property(string name, IMistType type, PropertyAccessor getter)
    {
        return new Property(name, type, new MemberModifiers { IsStatic = true }) { Getter = getter };
    }

    private static PropertyResult Read(MemberType owner, int ordinal = 0, params ConstructedType[] path)
    {
        TypeParameterDomainResolver.ProjectValues(owner);
        return new PropertyResult(owner.TypeParametersList[ordinal].ValueProperty!, owner, path);
    }

    private FieldResult Hits()
    {
        var field = new Field("hits", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = counter };
        return new FieldResult(field, counter, []);
    }

    [Fact]
    public void NewAndDefaultHaveNoValueThroughARefinementAndOneThroughALiteralOrACapture()
    {
        Assert.Same(counter.TypeParametersList[0], RefinementClosings.NoValue(slots.Closed(counter, refinement)));
        Assert.Null(RefinementClosings.NoValue(slots.Closed(counter, slots.Literal(15))));
        Assert.Null(RefinementClosings.NoValue(slots.Closed(counter, capture.Value)));
        Assert.Null(RefinementClosings.NoValue(slots.Int));
    }

    [Fact]
    public void CreationRequiresAnActualValueForTheConstructedTypesOwnDependentSlot()
    {
        var diagnostics = new DiagnosticBag();
        var unknown = slots.Closed(counter, UnknownType.Instance);
        var holder = HandBuiltModel.Class("Box<>");
        holder.TypeParametersList.Add(new TypeParameter("T", 0, holder.Scope, holder));

        Assert.True(RefinementClosings.RefuseCreation(unknown, HandBuiltModel.Node(), diagnostics));
        Assert.False(RefinementClosings.RefuseCreation(slots.Closed(holder, unknown), HandBuiltModel.Node(), diagnostics));
        Assert.False(RefinementClosings.RefuseCreation(slots.Closed(counter, slots.Literal(15)), HandBuiltModel.Node(), diagnostics));
        Assert.Equal("MIST0629", Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SpanCreationCanTakeItsLengthFromItsSource(bool readOnly)
    {
        var kind = readOnly ? WellKnownTypes.ReadOnlySpan : WellKnownTypes.Span;
        var span = new StructType(kind.Name, kind.Namespace, new Scope(null), null, null);
        span.TypeParametersList.Add(new TypeParameter("T", 0, span.Scope, span));
        span.TypeParametersList.Add(new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true, Domain = (MistType)slots.Int });
        var diagnostics = new DiagnosticBag();

        Assert.False(RefinementClosings.RefuseCreation(slots.Closed(span, slots.Int, UnknownType.Instance), HandBuiltModel.Node(), diagnostics));
        Assert.True(RefinementClosings.RefuseCreation(slots.Closed(span, slots.Int, refinement), HandBuiltModel.Node(), diagnostics));
        Assert.Equal("MIST0629", Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AStaticFieldAndAStaticAutoPropertyHaveNoValueThroughARefinement()
    {
        var closing = slots.Closed(counter, refinement);
        var store = Property("Store", slots.Int, new PropertyAccessor { IsAuto = true });

        Assert.NotNull(RefinementClosings.NoValue(closing, Hits()));
        Assert.NotNull(RefinementClosings.NoValue(closing, new PropertyResult(store, counter, [])));
        Assert.Null(RefinementClosings.NoValue(slots.Closed(counter, slots.Literal(15)), Hits()));
    }

    [Fact]
    public void StaticStorageHasNoValueThroughASlotWrittenUnknown()
    {
        var closing = slots.Closed(counter, UnknownType.Instance);
        var store = Property("Store", slots.Int, new PropertyAccessor { IsAuto = true });
        var four = Property("Four", slots.Int, new PropertyAccessor { Body = HandBuiltModel.Block() });
        var diagnostics = new DiagnosticBag();

        Assert.Same(counter.TypeParametersList[0], RefinementClosings.NoValue(closing, Hits()));
        Assert.Same(counter.TypeParametersList[0], RefinementClosings.NoValue(closing, new PropertyResult(store, counter, [])));
        Assert.Null(RefinementClosings.NoValue(closing, new PropertyResult(four, counter, [])));
        Assert.True(RefinementClosings.Refuse(closing, Hits(), HandBuiltModel.Node(), diagnostics));
        Assert.StartsWith("'Counter<unknown>' names no single value of 'N'", Assert.Single(diagnostics.ToImmutableArray()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StaticStorageOfABaseIsJudgedByTheBasesOwnSlotWhereTheTypeIsWrittenUnknown()
    {
        var derived = HandBuiltSlots.Generic(HandBuiltModel.Class("Sub<>"), "M", slots.ZeroOrPositive);
        var closing = slots.Closed(derived, UnknownType.Instance);
        var root = HandBuiltModel.Class("Root");

        Assert.Same(counter.TypeParametersList[0],
            RefinementClosings.NoValue(closing, Hits() with { BaseConstructions = [slots.Closed(counter, derived.TypeParametersList[0])] }));
        Assert.Null(RefinementClosings.NoValue(closing, Hits() with { BaseConstructions = [slots.Closed(counter, slots.Literal(4))] }));
        Assert.Null(RefinementClosings.NoValue(closing, Hits() with { DeclaringType = root }));
    }

    [Fact]
    public void StaticStorageBesideAnUnknownTypeArgumentKeepsItsValue()
    {
        var pair = HandBuiltModel.Class("Pair<>");
        pair.TypeParametersList.Add(new TypeParameter("T", 0, pair.Scope, pair));
        pair.TypeParametersList.Add(new TypeParameter("N", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int });

        Assert.Null(RefinementClosings.NoValue(slots.Closed(pair, UnknownType.Instance, slots.Literal(5)), Hits() with { DeclaringType = pair }));
    }

    [Fact]
    public void ADependentParameterReadThroughTheTypeHasNoValueWhereItsOwnSlotNamesNone()
    {
        var read = Read(counter);

        Assert.Same(counter.TypeParametersList[0], RefinementClosings.NoValue(slots.Closed(counter, refinement), read));
        Assert.Same(counter.TypeParametersList[0], RefinementClosings.NoValue(slots.Closed(counter, UnknownType.Instance), read));
        Assert.Null(RefinementClosings.NoValue(slots.Closed(counter, slots.Literal(15)), read));
        Assert.Null(RefinementClosings.NoValue(slots.Closed(counter, capture.Value), read));
        Assert.Null(RefinementClosings.NoValue(slots.Closed(counter, slots.Dependent("M")), read));
    }

    [Fact]
    public void ADependentParameterKeepsItsValueBesideASlotWrittenWithARefinement()
    {
        var pair = HandBuiltModel.Class("Pair<>");
        pair.TypeParametersList.Add(new TypeParameter("A", 0, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int });
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int });
        var closing = slots.Closed(pair, refinement, slots.Literal(5));

        Assert.Same(pair.TypeParametersList[0], RefinementClosings.NoValue(closing, Read(pair)));
        Assert.Null(RefinementClosings.NoValue(closing, Read(pair, 1)));
    }

    [Fact]
    public void AnInheritedDependentParameterIsReadThroughTheBaseItsTypeNames()
    {
        var derived = HandBuiltSlots.Generic(HandBuiltModel.Class("Sub<>"), "M", slots.ZeroOrPositive);
        var forwarded = Read(counter, 0, slots.Closed(counter, derived.TypeParametersList[0]));
        var pinned = Read(counter, 0, slots.Closed(counter, slots.Literal(4)));

        Assert.Same(counter.TypeParametersList[0], RefinementClosings.NoValue(slots.Closed(derived, refinement), forwarded));
        Assert.Null(RefinementClosings.NoValue(slots.Closed(derived, slots.Literal(15)), forwarded));
        Assert.Null(RefinementClosings.NoValue(slots.Closed(derived, refinement), pinned));
    }

    [Fact]
    public void AnIntrinsicsSlotFoundAsTheParameterItselfIsRefusedAlike()
    {
        var length = new TypeResult(slots.Array.TypeParametersList[1]);

        Assert.Same(slots.Array.TypeParametersList[1], RefinementClosings.NoValue(slots.ArrayOf(refinement), length));
        Assert.Null(RefinementClosings.NoValue(slots.ArrayOf(slots.Literal(3)), length));
    }

    [Fact]
    public void ARefusedSlotReadNamesTheSlotAndCallsItNoFieldOrProperty()
    {
        var diagnostics = new DiagnosticBag();

        Assert.True(RefinementClosings.Refuse(slots.Closed(counter, refinement), Read(counter), HandBuiltModel.Node(), diagnostics));

        var refused = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0629", refused.Number.Value);
        Assert.StartsWith("'Counter<Range>' names no single value of 'N'", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith("auto-property reached. Name a value instead.", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AStaticMethodAndAComputedPropertyAreLeftToStageFive()
    {
        var closing = slots.Closed(counter, refinement);
        var twice = new Method("Twice", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = counter };
        var four = Property("Four", slots.Int, new PropertyAccessor { Body = HandBuiltModel.Block() });

        Assert.Null(RefinementClosings.NoValue(closing, new MethodGroupResult([twice])));
        Assert.Null(RefinementClosings.NoValue(closing, new PropertyResult(four, counter, [])));
    }

    [Fact]
    public void TheRefusalSaysToNameAValueAndNamesTheMember()
    {
        var diagnostics = new DiagnosticBag();

        Assert.True(RefinementClosings.Refuse(slots.Closed(counter, refinement), Hits(), HandBuiltModel.Node(), diagnostics));
        Assert.False(RefinementClosings.Refuse(slots.Closed(counter, slots.Literal(15)), Hits(), HandBuiltModel.Node(), diagnostics));

        var refused = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0629", refused.Number.Value);
        Assert.Equal(
            "'Counter<Range>' names no single value of 'N', so it cannot be created, defaulted or have its static field or auto-property 'hits' reached. Name a value instead.",
            refused.Message);
    }

    [Fact]
    public void AStructClosingWithARefinementIsNeitherDefaultableNorStampable()
    {
        var closed = slots.Closed(tag, refinement);

        Assert.False(Defaultability.HasDefault(closed));
        Assert.Contains("'Range', which names no single value", Stampability.WhyNotStampable(closed), StringComparison.Ordinal);
    }

    [Fact]
    public void AStructClosingWithALiteralOrACaptureKeepsItsDefaultAndItsStamp()
    {
        foreach(var closed in new[] { slots.Closed(tag, slots.Literal(15)), slots.Closed(tag, capture.Value) })
        {
            Assert.True(Defaultability.HasDefault(closed));
            Assert.True(Stampability.IsStampable(closed));
        }
    }

    [Fact]
    public void AStructWithAFieldOfSuchAClosingHasADefaultOnlyWhereTheFieldHasAnInitializer()
    {
        Assert.False(Defaultability.IsDefaultable(Pair(initialized: false)));
        Assert.True(Defaultability.IsDefaultable(Pair(initialized: true)));
    }

    private StructType Pair(bool initialized)
    {
        var pair = HandBuiltModel.Struct("Pair");
        var field = new Field("A", slots.Closed(tag, refinement), OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = pair };

        if(initialized)
        {
            field.Initializer = HandBuiltModel.Literal(slots.Int, 0);
        }

        pair.FieldsList.Add(field);
        return pair;
    }
}