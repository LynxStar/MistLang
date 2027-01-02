using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class RefinementClosingDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly RefinementArgument range;
    private readonly UnknownValueType hidden;

    public RefinementClosingDecisionTests()
    {
        range = slots.Refinements.Built.Interner.GetOrCreateRefinement(
            slots.Int, slots.Refinements.Between(slots.Int, 11L, 29L, "Range"), slots.ZeroOrPositive);
        hidden = new UnknownValueType(slots.Int);
    }

    [Fact]
    public void OnlyTheSelectedAssemblyProvidesTheDecisions()
    {
        var target = typeof(RefinementClosingDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(RefinementClosings).Assembly;

        foreach(var type in new[]
        {
            typeof(RefinementDomains), typeof(ClosingValues), typeof(ValueGap), typeof(UnfilledSlot), typeof(ClosingRefusal), typeof(ISlotFacts),
            typeof(IAdmittedValues), typeof(IRefinementProofs), typeof(IRefinementArgumentSteps), typeof(IClosingFacts), typeof(IMemberClosing),
        })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("dependent", "refined, complete, forwards, close")]
    [InlineData("resolved", "refined, forwards, close")]
    [InlineData("foreign", "refined, complete, forwards")]
    [InlineData("unresolved", "refined, complete")]
    [InlineData("plain argument", "refined")]
    [InlineData("type parameter", "")]
    [InlineData("pack", "")]
    [InlineData("method's own", "")]
    public void OnlyAnEligibleSlotIsCompletedProvedAndClosed(string shape, string asked)
    {
        var slot = new TypeParameter("N", 0, new Scope(null), null)
        {
            IsDependent = shape != "type parameter",
            PackKind = shape == "pack" ? TypePackKind.Bracketed : TypePackKind.None,
            DeclaringMethod = shape == "method's own" ? new Method("Pick", slots.Int, [], new MemberModifiers()) : null,
            Domain = shape == "resolved" ? slots.ZeroOrPositive : null,
        };
        var questions = new Questions
        {
            Completed = shape == "unresolved" ? null : slots.ZeroOrPositive,
            Proven = shape != "foreign",
            Closed = range,
        };

        var argument = RefinementDomains.Argument(
            shape == "plain argument" ? slots.Int : range.Refinement, slot, domainsPending: false, questions, questions);

        Assert.Same(shape is "dependent" or "resolved" ? range : null, argument);
        Assert.Equal(asked, string.Join(", ", questions.Asked));
    }

    [Theory]
    [InlineData(true, "same struct", "refined, underlying, underlying, close")]
    [InlineData(true, "another struct", "refined, underlying, underlying, forwards")]
    [InlineData(true, "same class", "refined, underlying, forwards")]
    [InlineData(false, "same struct", "refined, forwards")]
    public void OnlyTheSamePendingStructIsClosedWithoutProof(bool pending, string shape, string asked)
    {
        MistType point = shape == "same class" ? HandBuiltModel.Class("Point") : HandBuiltModel.Struct("Point");
        var slot = new TypeParameter("P", 0, new Scope(null), null) { IsDependent = true, Domain = point };
        var written = HandBuiltModel.Refined(shape == "another struct" ? HandBuiltModel.Struct("Point") : point, "Right");
        var questions = new Questions { Closed = range };

        _ = RefinementDomains.Argument(written, slot, pending, questions, questions);

        Assert.Equal(asked, string.Join(", ", questions.Asked));
    }

    [Theory]
    [InlineData("Int", "AtLeastZero", true)]
    [InlineData("Range", "AtLeastZero", true)]
    [InlineData("Range", "AtLeastTwenty", false)]
    [InlineData("Range", "Int", true)]
    [InlineData("Word", "Int", false)]
    public void ValuesMustBeKnownToLieInsideTheDomain(string written, string domain, bool lies)
    {
        var argument = new RefinementArgument(slots.Int, Named(written), contract: null);

        Assert.Equal(lies, RefinementClosings.LiesInDomain(argument, Named(domain)));
    }

    [Theory]
    [InlineData("Range", "Int", true)]
    [InlineData("Word", "Int", false)]
    [InlineData("Int", "AtLeastZero", false)]
    public void AStampedTypeFitsWhereItForwardsAndHoldsTheTargetsRefinement(string source, string target, bool fits)
    {
        Assert.Equal(fits, RefinementClosings.StampedTypeFits(Named(source), Named(target)));
    }

    private IMistType Named(string name)
    {
        return name switch
        {
            "Int" => slots.Int,
            "Range" => range.Refinement,
            "AtLeastZero" => slots.ZeroOrPositive,
            "AtLeastTwenty" => slots.Refinements.Refine(slots.Int, ComparisonKind.GreaterThanOrEqual, 20L, name),
            "Word" => slots.Refinements.Regex("[a-z]+", name),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
    }

    [Theory]
    [InlineData("range", "5", "A", "A", "A")]
    [InlineData("5", "range", "B", "B", "B")]
    [InlineData("unknown", "range", "B", "A", "A")]
    [InlineData("hidden", "5", null, "A", "A")]
    [InlineData("5", "unknown", null, "B", "B")]
    [InlineData("5", "5", null, null, null)]
    public void TheFirstSlotThatNamesNoValueIsFound(string first, string second, string? refined, string? unspecified, string? uncreated)
    {
        var pair = Dependent(HandBuiltModel.Class("Pair<>"), "A", "B");
        var closing = slots.Closed(pair, Argument(first), Argument(second));

        Assert.Equal(refined, RefinementClosings.Slot(closing)?.Parameter.Name);
        Assert.Equal(unspecified, RefinementClosings.UnspecifiedSlot(closing)?.Name);
        Assert.Equal(uncreated, RefinementClosings.NoCreationValue(closing)?.Name);
    }

    [Theory]
    [InlineData("range", "range", "Inner")]
    [InlineData("5", "range", "Outer")]
    [InlineData("range", "5", "Inner")]
    [InlineData("5", "5", null)]
    public void ATypesOwnSlotIsReadBeforeTheOneAroundIt(string inner, string outer, string? found)
    {
        var around = new ConstructedType(Dependent(HandBuiltModel.Class("Around<>"), "Outer"), [Argument(outer)]);
        var closing = new ConstructedType(Dependent(HandBuiltModel.Class("Within<>"), "Inner"), [Argument(inner)], around);

        Assert.Equal(found, RefinementClosings.Slot(closing)?.Parameter.Name);
        Assert.Equal(found, RefinementClosings.NoValue(closing)?.Name);
        Assert.Equal(inner == "range" ? "range" : outer, ReferenceEquals(RefinementClosings.Slot(closing)?.Argument, range) ? "range" : "5");
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("pack")]
    [InlineData("past the arguments")]
    public void ASlotOfAnotherKindIsPassedOver(string shape)
    {
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", shape == "past the arguments" ? 1 : 0, box.Scope, box)
        {
            IsDependent = shape != "plain",
            PackKind = shape == "pack" ? TypePackKind.Bracketed : TypePackKind.None,
        });

        Assert.Null(RefinementClosings.Slot(new ConstructedType(box, [range])));
        Assert.Null(RefinementClosings.UnspecifiedSlot(new ConstructedType(box, [hidden])));
    }

    [Fact]
    public void ASpansUnknownLengthIsNoGapInCreationButTheTypeAroundItIsStillRead()
    {
        var span = Dependent(new StructType(WellKnownTypes.Span.Name, WellKnownTypes.Span.Namespace, new Scope(null), null, null), "Length");
        var around = new ConstructedType(Dependent(HandBuiltModel.Class("Around<>"), "Outer"), [hidden]);

        Assert.Null(RefinementClosings.NoCreationValue(new ConstructedType(span, [hidden])));
        Assert.Equal("Length", RefinementClosings.UnspecifiedSlot(new ConstructedType(span, [hidden]))?.Name);
        Assert.Equal("Outer", RefinementClosings.NoCreationValue(new ConstructedType(span, [hidden], around))?.Name);
    }

    [Fact]
    public void StorageNeedsAValueWhereATupleHoldsARefinedClosingAtAnyDepth()
    {
        var cell = Dependent(HandBuiltModel.Class("Cell<>"), "N");
        var refined = slots.Closed(cell, range);
        var supplied = Dependent(HandBuiltModel.Struct("Supplied<>"), "N");
        supplied.Modifiers = new MemberModifiers { IsIntrinsic = true };

        Assert.True(RefinementClosings.StorageNeedsValue(refined));
        Assert.True(RefinementClosings.StorageNeedsValue(new TupleType([slots.Int, new TupleType([slots.Int, refined])])));
        Assert.False(RefinementClosings.StorageNeedsValue(new TupleType([slots.Int, slots.Closed(cell, hidden)])));
        Assert.False(RefinementClosings.StorageNeedsValue(new TupleType([slots.Closed(supplied, range)])));
        Assert.False(RefinementClosings.StorageNeedsValue(slots.Int));
    }

    [Theory]
    [InlineData("hidden", "hidden", "N")]
    [InlineData("5", "hidden", "M")]
    [InlineData("range", "hidden", "M")]
    [InlineData("range", "5", null)]
    public void InheritedStorageIsMissingOnlyWhereItsOwnerIsClosedOverAnUnknown(string inner, string outer, string? found)
    {
        var around = Dependent(HandBuiltModel.Class("Around<>"), "M");
        var owner = Dependent(new ClassType("Store<>", "Probe", new Scope(null), around, null), "N");
        var heir = HandBuiltModel.Class("Heir");
        var hits = new Field("hits", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var path = new ConstructedType(owner, [Argument(inner)], new ConstructedType(around, [Argument(outer)]));

        Assert.Equal(found, RefinementClosings.NoValue(heir, new FieldResult(hits, owner, [path]))?.Name);
    }

    [Fact]
    public void AnInstanceFieldIsReachedThroughNoStorageOfTheType()
    {
        var cell = Dependent(HandBuiltModel.Class("Cell<>"), "N");
        var own = new Field("own", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = cell };
        var store = new Property("Store", slots.Int, new MemberModifiers()) { Getter = new PropertyAccessor { IsAuto = true } };

        Assert.False(RefinementClosings.HoldsStorage(new FieldResult(own, cell, [])));
        Assert.False(RefinementClosings.HoldsStorage(new PropertyResult(store, cell, [])));
        Assert.Null(RefinementClosings.NoValue(slots.Closed(cell, range), new FieldResult(own, cell, [])));
    }

    [Fact]
    public void ARefusedStaticPropertyIsNamed()
    {
        var cell = Dependent(HandBuiltModel.Class("Cell<>"), "N");
        var store = new Property("Store", slots.Int, new MemberModifiers { IsStatic = true }) { Getter = new PropertyAccessor { IsAuto = true } };
        var diagnostics = new DiagnosticBag();

        Assert.True(RefinementClosings.Refuse(slots.Closed(cell, range), new PropertyResult(store, cell, []), HandBuiltModel.Node(), diagnostics));
        Assert.Contains("auto-property 'Store' reached", Assert.Single(diagnostics.ToImmutableArray()).Message, StringComparison.Ordinal);
    }

    private IMistType Argument(string name)
    {
        return name switch
        {
            "range" => range,
            "hidden" => hidden,
            "unknown" => UnknownType.Instance,
            _ => slots.Literal(5),
        };
    }

    private MemberType Dependent(MemberType definition, params string[] names)
    {
        foreach(var name in names)
        {
            definition.TypeParametersList.Add(
                new TypeParameter(name, definition.TypeParametersList.Count, definition.Scope, definition) { IsDependent = true, Domain = (MistType)slots.Int });
        }

        return definition;
    }

    private sealed class Questions : IRefinementProofs, IRefinementArgumentSteps
    {
        public List<string> Asked { get; } = [];

        public MistType? Completed { get; init; }

        public bool Proven { get; init; }

        public required IMistType Closed { get; init; }

        public void Complete(ITypeParameter slot)
        {
            Asked.Add("complete");
            ((TypeParameter)slot).Domain = Completed;
        }

        public IMistType Close(IMistType written, IMistType domain, ITypeParameter slot)
        {
            Asked.Add("close");
            return Closed;
        }

        public bool IsDependent(ITypeParameter slot)
        {
            return ((TypeParameter)slot).IsDependent;
        }

        public bool IsPack(ITypeParameter slot)
        {
            return ((TypeParameter)slot).IsPack;
        }

        public bool IsOfMethod(ITypeParameter slot)
        {
            return ((TypeParameter)slot).DeclaringMethod is not null;
        }

        public IRefinedType? RefinementOf(IMistType subject)
        {
            Asked.Add("refined");
            return subject as IRefinedType;
        }

        public IMistType Underlying(IMistType subject)
        {
            Asked.Add("underlying");
            return subject is IRefinedType refined ? refined.BaseType : subject;
        }

        public bool Forwards(IMistType source, IMistType target)
        {
            Asked.Add("forwards");
            return Proven;
        }

        public bool Includes(IMistType source, IRefinedType refinement)
        {
            throw new NotSupportedException();
        }

        public bool IsReadonlyStampable(IMistType domain)
        {
            throw new NotSupportedException();
        }

        public IAdmittedValues? ValuesOf(IMistType subject)
        {
            throw new NotSupportedException();
        }

        public IAdmittedValues Everything()
        {
            throw new NotSupportedException();
        }
    }
}