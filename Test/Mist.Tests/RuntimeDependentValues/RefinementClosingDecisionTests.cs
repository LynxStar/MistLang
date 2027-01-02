using System.Reflection;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class RefinementClosingDecisionTests
{
    private readonly ClassType integer = HandBuiltModel.Class("Int");
    private readonly RefinedType domain;
    private readonly ClosingFacts facts = new();
    private readonly RefinementArgument range;
    private readonly UnknownValueType hidden;

    public RefinementClosingDecisionTests()
    {
        domain = HandBuiltModel.Refined(integer, "Domain");
        range = new RefinementArgument(integer, HandBuiltModel.Refined(integer, "Range"), domain);
        hidden = new UnknownValueType(integer);
        facts.Forms[range] = TypeForm.Refinement;
        facts.Forms[hidden] = TypeForm.UnknownValue;
        facts.Forms[UnknownType.Instance] = TypeForm.Unknown;
    }

    [Fact]
    public void OnlyTheSelectedAssemblyProvidesTheDecisions()
    {
        var target = typeof(RefinementClosingDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(RefinementClosings).Assembly;

        foreach(var type in new[]
        {
            typeof(RefinementDomains), typeof(ClosingValues), typeof(ValueGap), typeof(UnfilledSlot), typeof(ClosingRefusal), typeof(IValueSlots),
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
            DeclaringMethod = shape == "method's own" ? new Method("Pick", integer, [], new MemberModifiers()) : null,
            Domain = shape == "resolved" ? domain : null,
        };
        var questions = new Questions
        {
            Completed = shape == "unresolved" ? null : domain,
            Proven = shape != "foreign",
            Closed = range,
        };

        var argument = RefinementDomains.Argument(
            shape == "plain argument" ? integer : range.Refinement, slot, domainsPending: false, questions, questions);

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
    [InlineData("plain", true, "stampable, refined")]
    [InlineData("unknown source", false, "stampable, refined, source values")]
    [InlineData("unknown domain", true, "stampable, refined, source values, domain values, everything, subset")]
    [InlineData("included", true, "stampable, refined, source values, domain values, subset")]
    [InlineData("excluded", false, "stampable, refined, source values, domain values, subset")]
    public void DomainMembershipUsesOnlyKnownValuesAndAnUnknownDomainAdmitsEverything(string shape, bool lies, string asked)
    {
        var written = shape == "plain" ? integer : range.Refinement;
        var questions = new Questions { Closed = range, Source = written, Target = domain };
        var admitted = new Values(questions.Asked, expected: null, included: true);
        var target = shape == "unknown domain" ? null : admitted;
        questions.AllValues = admitted;
        questions.Values[written] = shape == "unknown source" ? null : new Values(questions.Asked, target ?? admitted, lies);
        questions.Values[domain] = target;

        Assert.Equal(lies, RefinementDomains.LiesInDomain(written, domain, questions));
        Assert.Equal(asked, string.Join(", ", questions.Asked));
    }

    [Theory]
    [InlineData(false, false, false, false, "forwards")]
    [InlineData(true, false, false, true, "forwards, refined")]
    [InlineData(true, true, false, false, "forwards, refined, includes")]
    [InlineData(true, true, true, true, "forwards, refined, includes")]
    public void AStampedTypeRequiresForwardingBeforeAnyTargetRefinementProof(bool forwards, bool refined, bool includes, bool fits, string asked)
    {
        var target = refined ? (IMistType)domain : integer;
        var questions = new Questions { Closed = range, Source = range.Refinement, Target = target, Proven = forwards, Included = includes };

        Assert.Equal(fits, RefinementDomains.StampedTypeFits(range.Refinement, target, questions));
        Assert.Equal(asked, string.Join(", ", questions.Asked));
    }

    [Theory]
    [InlineData(false, "stampable, forwards")]
    [InlineData(true, "stampable, forwards, refined")]
    public void AReadonlyStampableDomainUsesTypeCompatibility(bool forwards, string asked)
    {
        var questions = new Questions { Closed = range, Source = range.Refinement, Target = integer, Proven = forwards, ReadonlyStampable = true };

        Assert.Equal(forwards, RefinementDomains.LiesInDomain(range.Refinement, integer, questions));
        Assert.Equal(asked, string.Join(", ", questions.Asked));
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
        var closing = new ConstructedType(pair, [Argument(first), Argument(second)]);

        Assert.Equal(refined, ClosingValues.Find(closing, ValueGap.Refinement, facts, facts)?.Parameter.Name);
        Assert.Equal(unspecified, ClosingValues.Find(closing, ValueGap.Unspecified, facts, facts)?.Parameter.Name);
        Assert.Equal(uncreated, ClosingValues.Find(closing, ValueGap.Creation, facts, facts)?.Parameter.Name);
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

        Assert.Equal(found, ClosingValues.Find(closing, ValueGap.Refinement, facts, facts)?.Parameter.Name);
        Assert.Equal(found, ClosingValues.NoValue(closing, null, facts, facts)?.Name);
        Assert.Equal(inner == "range" ? "range" : outer, ReferenceEquals(ClosingValues.Find(closing, ValueGap.Refinement, facts, facts)?.Argument, range) ? "range" : "5");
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

        Assert.Null(ClosingValues.Find(new ConstructedType(box, [range]), ValueGap.Refinement, facts, facts));
        Assert.Null(ClosingValues.Find(new ConstructedType(box, [hidden]), ValueGap.Unspecified, facts, facts));
    }

    [Fact]
    public void ASpansUnknownLengthIsNoGapInCreationButTheTypeAroundItIsStillRead()
    {
        var span = Dependent(new StructType(WellKnownTypes.Span.Name, WellKnownTypes.Span.Namespace, new Scope(null), null, null), "Length");
        facts.Span = span;
        var around = new ConstructedType(Dependent(HandBuiltModel.Class("Around<>"), "Outer"), [hidden]);

        Assert.Null(ClosingValues.Find(new ConstructedType(span, [hidden]), ValueGap.Creation, facts, facts));
        Assert.Equal("Length", ClosingValues.Find(new ConstructedType(span, [hidden]), ValueGap.Unspecified, facts, facts)?.Parameter.Name);
        Assert.Equal("Outer", ClosingValues.Find(new ConstructedType(span, [hidden], around), ValueGap.Creation, facts, facts)?.Parameter.Name);
    }

    [Fact]
    public void StorageNeedsAValueWhereATupleHoldsARefinedClosingAtAnyDepth()
    {
        var cell = Dependent(HandBuiltModel.Class("Cell<>"), "N");
        var refined = new ConstructedType(cell, [range]);
        var supplied = Dependent(HandBuiltModel.Struct("Supplied<>"), "N");
        supplied.Modifiers = new MemberModifiers { IsIntrinsic = true };

        Assert.True(ClosingValues.StorageNeedsValue(refined, facts, facts));
        Assert.True(ClosingValues.StorageNeedsValue(new TupleType([integer, new TupleType([integer, refined])]), facts, facts));
        Assert.False(ClosingValues.StorageNeedsValue(new TupleType([integer, new ConstructedType(cell, [hidden])]), facts, facts));
        Assert.False(ClosingValues.StorageNeedsValue(new TupleType([new ConstructedType(supplied, [range])]), facts, facts));
        Assert.False(ClosingValues.StorageNeedsValue(integer, facts, facts));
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
        var hits = new Field("hits", integer, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var member = new FieldResult(hits, owner, []);
        facts.Arguments[owner.TypeParametersList[0]] = Argument(inner);
        facts.Arguments[around.TypeParametersList[0]] = Argument(outer);
        facts.Subject = heir;
        facts.Member = member;

        Assert.Equal(found, ClosingValues.NoValue(heir, member, facts, facts)?.Name);
        Assert.Equal(inner == "hidden" ? "N" : "N, M", string.Join(", ", facts.ReadSlots.Select(slot => slot.Name)));
        Assert.Equal(1, facts.Closings);
    }

    [Fact]
    public void AnInstanceFieldIsReachedThroughNoStorageOfTheType()
    {
        var cell = Dependent(HandBuiltModel.Class("Cell<>"), "N");
        var own = new Field("own", integer, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = cell };
        var store = new Property("Store", integer, new MemberModifiers()) { Getter = new PropertyAccessor { IsAuto = true } };

        Assert.False(ClosingValues.HoldsStorage(new FieldResult(own, cell, []), facts));
        Assert.False(ClosingValues.HoldsStorage(new PropertyResult(store, cell, []), facts));
        Assert.Null(ClosingValues.NoValue(new ConstructedType(cell, [range]), new FieldResult(own, cell, []), facts, facts));
    }

    [Fact]
    public void ARefusedStaticPropertyIsNamed()
    {
        var cell = Dependent(HandBuiltModel.Class("Cell<>"), "N");
        var store = new Property("Store", integer, new MemberModifiers { IsStatic = true }) { Getter = new PropertyAccessor { IsAuto = true } };
        var refusal = ClosingValues.Refusal(new ConstructedType(cell, [range]), new PropertyResult(store, cell, []), facts, facts);

        Assert.NotNull(refusal);
        Assert.Same(cell.TypeParametersList[0], refusal.Parameter);
        Assert.Equal("Store", refusal.Member);
    }

    private IMistType Argument(string name)
    {
        return name switch
        {
            "range" => range,
            "hidden" => hidden,
            "unknown" => UnknownType.Instance,
            _ => new LiftedType(integer, 5L),
        };
    }

    private MemberType Dependent(MemberType definition, params string[] names)
    {
        foreach(var name in names)
        {
            definition.TypeParametersList.Add(
                new TypeParameter(name, definition.TypeParametersList.Count, definition.Scope, definition) { IsDependent = true, Domain = integer });
        }

        return definition;
    }

    private sealed class Questions : IRefinementProofs, IRefinementArgumentSteps
    {
        public List<string> Asked { get; } = [];

        public MistType? Completed { get; init; }

        public bool Proven { get; init; }

        public required IMistType Closed { get; init; }

        public IMistType? Source { get; init; }

        public IMistType? Target { get; init; }

        public bool Included { get; init; }

        public bool ReadonlyStampable { get; init; }

        public Dictionary<IMistType, IAdmittedValues?> Values { get; } = [];

        public IAdmittedValues? AllValues { get; set; }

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
            if(Source is not null)
            {
                Assert.Same(Source, source);
                Assert.Same(Target, target);
            }

            return Proven;
        }

        public bool Includes(IMistType source, IRefinedType refinement)
        {
            Asked.Add("includes");
            Assert.Same(Source, source);
            Assert.Same(Target, refinement);
            return Included;
        }

        public bool IsReadonlyStampable(IMistType domain)
        {
            Asked.Add("stampable");
            Assert.Same(Target, domain);
            return ReadonlyStampable;
        }

        public IAdmittedValues? ValuesOf(IMistType subject)
        {
            Asked.Add(ReferenceEquals(subject, Source) ? "source values" : "domain values");
            return Values[subject];
        }

        public IAdmittedValues Everything()
        {
            Asked.Add("everything");
            return AllValues ?? throw new NotSupportedException();
        }
    }

    private sealed class Values(List<string> asked, IAdmittedValues? expected, bool included) : IAdmittedValues
    {
        public bool IsSubsetOf(IAdmittedValues other)
        {
            asked.Add("subset");
            Assert.Same(expected, other);
            return included;
        }
    }

    private sealed class ClosingFacts : IClosingFacts, IMemberClosing, ITypeReading
    {
        public Dictionary<ITypeParameter, IMistType> Arguments { get; } = [];

        public Dictionary<IMistType, TypeForm> Forms { get; } = [];

        public List<ITypeParameter> ReadSlots { get; } = [];

        public IMistType? Subject { get; set; }

        public LookupResult? Member { get; set; }

        public IMistType? Span { get; set; }

        public int Closings { get; private set; }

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
            throw new NotSupportedException();
        }

        public IMistType Unwrapped(IMistType subject)
        {
            return subject;
        }

        public bool IsSpan(IMistType definition)
        {
            return ReferenceEquals(Span, definition);
        }

        public ITypeParameter? ProjectedSlot(IProperty property)
        {
            return null;
        }

        public bool HasBackingStorage(IProperty property)
        {
            return true;
        }

        public IMemberClosing ClosingAt(IMistType subject, LookupResult member)
        {
            Assert.Same(Subject, subject);
            Assert.Same(Member, member);
            Closings++;
            return this;
        }

        public IMistType ArgumentOf(ITypeParameter slot)
        {
            ReadSlots.Add(slot);
            return Arguments[slot];
        }

        public TypeForm FormOf(IMistType subject)
        {
            return Forms.GetValueOrDefault(subject, TypeForm.Other);
        }

        public IReadOnlyList<ITypeParameter> TypeParametersOf(IMistType definition)
        {
            return ((IMemberType)definition).TypeParameters;
        }

        public IMistType DomainOf(IMistType value)
        {
            throw new NotSupportedException();
        }

        public string WrittenNameOf(IMistType value)
        {
            throw new NotSupportedException();
        }

        public IReadOnlyList<IMistType> ElementsOf(IMistType pack)
        {
            throw new NotSupportedException();
        }

        public string NamespaceOf(IMistType declared)
        {
            throw new NotSupportedException();
        }

        public IMistType? ProjectionSourceOf(IMistType definition)
        {
            throw new NotSupportedException();
        }

        public OwnershipKind ProjectionModeOf(IMistType definition)
        {
            throw new NotSupportedException();
        }

        public string QualifierOf(OwnershipKind ownership)
        {
            throw new NotSupportedException();
        }

        public TypePackKind PackKindOf(ITypeParameter parameter)
        {
            throw new NotSupportedException();
        }

        public OwnershipKind? ProjectedOwnershipOf(ITypeParameter parameter)
        {
            throw new NotSupportedException();
        }

        public IMethod? DeclaringMethodOf(ITypeParameter parameter)
        {
            throw new NotSupportedException();
        }

        public IExtensionBlock? ExtensionBlockOf(ITypeParameter parameter)
        {
            throw new NotSupportedException();
        }

        public bool SpellsAsBase(IRefinedType refined)
        {
            throw new NotSupportedException();
        }

        public IReadOnlyList<ITypeParameter> ClosedParametersOf(IRefinedType refined)
        {
            throw new NotSupportedException();
        }

        public IMistType? ClosingOf(IRefinedType refined, ITypeParameter parameter)
        {
            throw new NotSupportedException();
        }

        public IMistType? DeclaringTypeOf(IMethod method)
        {
            throw new NotSupportedException();
        }

        public bool IsExtensionMethod(IMethod method)
        {
            throw new NotSupportedException();
        }

        public IMistType? ReceiverTypeOf(IExtensionBlock block)
        {
            throw new NotSupportedException();
        }
    }
}