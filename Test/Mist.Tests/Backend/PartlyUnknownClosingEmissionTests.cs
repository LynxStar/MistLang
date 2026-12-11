using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A closing that holds <c>unknown</c>, from the route decision to what is emitted (runtime-dependent-values
/// design, <em>Two routes</em>, Requirements 9.7 and 11.6): a test against it names the declaration's nominal
/// base and checks a literal slot through the base's getter, a test against an abstract's closing counts the
/// object's fitting closings, a read through it is that getter, the class and the abstract declare and answer
/// the base, a member reached through it is reached statically on the base or on the type it is inherited from, a
/// struct's binding is a copy, a field reached through it and the binding itself are lent by location, and a closing
/// that is only passed leaves the declaration on the carrier route, spelled as the base, where a struct element is read
/// as a copy.
/// </summary>
[Trait("Tier", "2")]
public sealed class PartlyUnknownClosingEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType pair;
    private readonly ClassType ring;
    private readonly AbstractType sized;
    private readonly AbstractType twoSlots;
    private readonly StructType tag;
    private readonly Field id;

    public PartlyUnknownClosingEmissionTests()
    {
        pair = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("P<,>"), "A", slots.Int);
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int });
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("R<>"), "Capacity", slots.Int);
        sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        twoSlots = (AbstractType)HandBuiltSlots.Generic(new AbstractType("IP<,>", "Probe", new Scope(null), null, null), "A", slots.Int);
        twoSlots.TypeParametersList.Add(new TypeParameter("B", 1, twoSlots.Scope, twoSlots) { IsDependent = true, Domain = (MistType)slots.Int });
        tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.Int);
        id = new Field("Id", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = tag };
        tag.FieldsList.Add(id);

        foreach(var type in new MemberType[] { pair, ring, sized, twoSlots, tag })
        {
            type.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
            TypeParameterDomainResolver.ProjectValues(type);
        }
    }

    private IDisposable Routed(IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings, IEnumerable<TypeParameter> reads)
    {
        return SlotRoutes.Enter(SlotRoutes.Discover(closings, reads, [pair, ring, sized, twoSlots, tag]));
    }

    private static string Is(HandBuiltSlots slots, IMistType tested, string? binding)
    {
        var test = new TypeTestPattern(HandBuiltModel.Node(), tested, binding is null ? null : new LocalVariable(binding, tested));
        return PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), test, slots.Refinements.Bool));
    }

    [Fact]
    public void ATestAgainstAClosingOfUnknownsNamesTheBaseSoAValueWithNoNominalRelationFailsIt()
    {
        var unknowns = slots.Closed(pair, UnknownType.Instance, UnknownType.Instance);
        var test = new TypeTestPattern(HandBuiltModel.Node(), unknowns, null);
        using var routes = Routed([(pair, unknowns.TypeArguments)], SlotRoutes.Unspelled(test));
        using var bases = SlotBases.Enter([pair], []);

        Assert.False(SlotRoutes.IsValueRouted(pair.TypeParametersList[0]));
        Assert.Equal("x is object and Probe.P__Any", Is(slots, unknowns, null));
    }

    [Fact]
    public void ATestAgainstAClosingWithALiteralSlotChecksThatSlotThroughTheBasesGetter()
    {
        var three = slots.Closed(pair, UnknownType.Instance, slots.Literal(3));
        using var routes = Routed([(pair, three.TypeArguments)], SlotRoutes.Unspelled(new TypeTestPattern(HandBuiltModel.Node(), three, null)));
        using var bases = SlotBases.Enter([pair], [pair]);

        Assert.Equal("x is object and Probe.P__Any { __B: 3 }", Is(slots, three, null));
        Assert.Equal("x is object and Probe.P__Any { __B: 3 } p", Is(slots, three, "p"));
    }

    [Fact]
    public void ASlotReadThroughAClosingThatHoldsUnknownIsTheBasesGetter()
    {
        var b = pair.TypeParametersList[1];
        var closing = slots.Closed(pair, UnknownType.Instance, slots.Literal(3));
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(closing, "p"), b.Name, slots.Int, member: new TypeResult(b));
        using var routes = Routed([(pair, closing.TypeArguments)], SlotRoutes.ReadThroughUnknown(read) is { } slot ? [slot] : []);
        using var bases = SlotBases.Enter([pair], [pair]);

        Assert.False(SlotRoutes.IsValueRouted(b));
        Assert.Equal("((Probe.P__Any)p).__B", PropertyPatternEmissionTests.Emit(read));
    }

    [Fact]
    public void AClassDeclaresItsBaseBesideItAndAnswersEachGetterFromItsCarrier()
    {
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], [ring]);

        var body = TypeBody(ring);

        Assert.Contains("public class R<TCapacity> : R__Any", body);
        Assert.Contains("int R__Any.__Capacity => ((int)TCapacity.Value);", body);
        Assert.Contains("public interface R__Any", body);
        Assert.Contains("int __Capacity { get; }", body);
    }

    [Fact]
    public void AnAbstractExtendsItsBaseAndAnswersTheCountOfFittingClosingsForEveryImplementingType()
    {
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([sized], [sized]);

        var body = TypeBody(sized);

        Assert.Contains("public interface ISized<TN> : ISized__Any", body);
        Assert.Contains("int ISized__Any.__Fits(int? __N) => ((__N is null || __N == ((int)TN.Value)) ? 1 : 0);", body);
        Assert.Contains("public interface ISized__Any", body);
        Assert.Contains("int __Fits(int? __N);", body);
        Assert.DoesNotContain("int __N { get; }", body);
    }

    [Fact]
    public void ABaseWhoseGettersNoTestNeedsDeclaresNone()
    {
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], []);

        var body = TypeBody(ring);

        Assert.Contains("public class R<TCapacity> : R__Any", body);
        Assert.Contains("public interface R__Any", body);
        Assert.DoesNotContain("int R__Any.__Capacity => ((int)TCapacity.Value);", body);
        Assert.DoesNotContain("int __Capacity { get; }", body);
    }

    [Fact]
    public void ATestAgainstAnAbstractsClosingPassesWhereExactlyOneOfTheObjectsClosingsFits()
    {
        var three = slots.Closed(twoSlots, UnknownType.Instance, slots.Literal(3));
        var unknowns = slots.Closed(twoSlots, UnknownType.Instance, UnknownType.Instance);
        using var routes = Routed([], []);
        var two = HandBuiltModel.Class("Two");
        using var bases = SlotBases.Enter([twoSlots], [], Aggregated(two, slots.Closed(twoSlots, slots.Literal(1), slots.Literal(3)), slots.Closed(twoSlots, slots.Literal(2), slots.Literal(4))));

        Assert.Matches(@"^\(x is object and Probe\.IP__Any (__\w+) && \1\.__Fits\(null, 3\) == 1\)$", Is(slots, three, null));
        Assert.Matches(@"^\(x is object and Probe\.IP__Any (__\w+) && \1\.__Fits\(null, null\) == 1\)$", Is(slots, unknowns, null));
    }

    [Fact]
    public void ATestAgainstAnAbstractNoTypeReachesTwiceNeedsNoCountWhereEverySlotIsUnknown()
    {
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([sized], []);

        Assert.Equal("x is object and Probe.ISized__Any", Is(slots, slots.Closed(sized, UnknownType.Instance), null));
    }

    [Fact]
    public void ATypeReachingAnAbstractAtTwoClosingsAnswersTheCountForBoth()
    {
        using var routes = Routed([], []);
        var two = HandBuiltModel.Class("Two");
        two.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        using var bases = SlotBases.Enter([twoSlots], [], Aggregated(two, slots.Closed(twoSlots, slots.Literal(1), slots.Literal(3)), slots.Closed(twoSlots, slots.Literal(2), slots.Literal(4))));

        Assert.Contains(
            "int Probe.IP__Any.__Fits(int? __A, int? __B) => ((__A is null || __A == ((int)1)) && (__B is null || __B == ((int)3)) ? 1 : 0) + ((__A is null || __A == ((int)2)) && (__B is null || __B == ((int)4)) ? 1 : 0);",
            TypeBody(two));
    }

    [Fact]
    public void AStructBindingIsACopyOfTheTestedValueAndItsFieldIsReachedInItsOwnBox()
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var t = new LocalVariable("t", unknown);
        var test = new TypeTestPattern(HandBuiltModel.Node(), unknown, t);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), t);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Id", slots.Int, member: new FieldResult(id, tag, []));
        var write = new AssignmentExpression(HandBuiltModel.Node(), read, HandBuiltModel.Literal(slots.Int, 5), slots.Int);
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([tag], [], copied: [t], forwarded: Forwarding(tag, id));

        Assert.Equal(
            "x is object and Probe.Tag__Any and Probe.Tag__Any { __Copy: var t }",
            PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), test, slots.Refinements.Bool)));
        Assert.Equal("t.__Copy", PropertyPatternEmissionTests.Emit(new LocalReferenceExpression(HandBuiltModel.Node(), t)));
        Assert.Equal("t.__Ref_Id()", PropertyPatternEmissionTests.Emit(read));
        Assert.Equal("t.__Ref_Id() = 5", PropertyPatternEmissionTests.Emit(write));
        var body = TypeBody(tag);
        Assert.Contains("Tag__Any Tag__Any.__Copy => this;", body);
        Assert.Contains("Tag__Any __Copy { get; }", body);
        Assert.Contains("ref int Tag__Any.__Ref_Id() => ref System.Runtime.CompilerServices.Unsafe.AsRef(in Id);", body);
        Assert.Contains("ref int __Ref_Id();", body);
    }

    [Fact]
    public void ACallReachedThroughTheBaseIsItsForwarderWhichTheCarrierAnswersWithTheMethodItself()
    {
        var function = new FunctionType([slots.Int], slots.Int);
        var apply = new Method("Apply", slots.Int, [new Parameter("f", function)], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = ring };
        var unknown = slots.Closed(ring, UnknownType.Instance);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(unknown, "r"), "Apply", slots.Int);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [new LocalVariable("n", slots.Int)], HandBuiltModel.Literal(slots.Int, 1), null, false, function);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [lambda], slots.Int, apply, [function]);
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], [], forwarded: Forwarding(ring, apply));

        Assert.Equal("((Probe.R__Any)(object)r).__Call_Apply((int n) => 1)", PropertyPatternEmissionTests.Emit(call));
        var body = TypeBody(ring);
        Assert.Contains("int R__Any.__Call_Apply(System.Func<int, int> f) => this.Apply(f);", body);
        Assert.Contains("int __Call_Apply(System.Func<int, int> f);", body);
    }

    [Fact]
    public void AMemberWhoseTypeNamesADependentSlotIsReadThroughTheBaseWithThatSlotUnknown()
    {
        var self = slots.Closed(ring, ring.TypeParametersList[0]);
        var same = new Method("Same", self, [new Parameter("other", self)], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = ring };
        var held = new Field("Held", self, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = ring };
        ring.FieldsList.Add(held);
        var unknown = slots.Closed(ring, UnknownType.Instance);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(unknown, "r"), "Held", unknown, member: new FieldResult(held, ring, []));
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], [], forwarded: Forwarding(ring, same, held));

        Assert.Equal("((Probe.R__Any)(object)r).__Field_Held", PropertyPatternEmissionTests.Emit(read));
        var body = TypeBody(ring);
        Assert.Contains("Probe.R__Any R__Any.__Call_Same(Probe.R__Any other) => this.Same((Probe.R<TCapacity>)other);", body);
        Assert.Contains("Probe.R__Any __Call_Same(Probe.R__Any other);", body);
        Assert.Contains("Probe.R__Any R__Any.__Field_Held { get => this.Held; set => this.Held = (Probe.R<TCapacity>)value; }", body);
        Assert.Contains("Probe.R__Any __Field_Held { get; set; }", body);
    }

    [Fact]
    public void AMemberInheritedFromATypeTheClosingFixesIsReachedOnThatType()
    {
        var parent = HandBuiltModel.Class("Parent");
        parent.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var count = new Field("Count", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = parent };
        parent.FieldsList.Add(count);
        var access = new MemberAccessExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Closed(ring, UnknownType.Instance), "r"), "Count", slots.Int, member: new FieldResult(count, ring, [new ConstructedType(parent, [])]));
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], []);

        Assert.Equal("ref ((Probe.Parent)(object)r).Count", Lent(access, ByRefDirection.Ref));
        Assert.Equal("((Probe.Parent)(object)r).Count", Lent(access, ByRefDirection.None));
    }

    [Fact]
    public void AValueOfTheBaseEntersAPlaceOfAnotherTypeThroughObjectAndAnIndexerIsReachedOnTheBase()
    {
        var foo = new AbstractType("IFoo", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var indexer = new Indexer(slots.Int, [new Parameter("i", slots.Int)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = ring,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        var unknown = slots.Closed(ring, UnknownType.Instance);
        var r = HandBuiltRefinements.Local(unknown, "r");
        var index = new IndexExpression(HandBuiltModel.Node(), r, HandBuiltModel.Literal(slots.Int, 2), slots.Int) { Indexer = indexer };
        var written = new AssignmentExpression(HandBuiltModel.Node(), index, HandBuiltModel.Literal(slots.Int, 4), slots.Int);
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], [], forwarded: Forwarding(ring, indexer));

        var writer = new CSharpWriter();
        BodyEmitter.EmitEntering(r, foo, writer, new DiagnosticBag());

        Assert.Equal("((IFoo)(object)r)", writer.ToString());
        Assert.Equal("((Probe.R__Any)(object)r)[2]", PropertyPatternEmissionTests.Emit(index));
        Assert.Equal("((Probe.R__Any)(object)r)[2] = 4", PropertyPatternEmissionTests.Emit(written));
        var body = TypeBody(ring);
        Assert.Contains("int R__Any.this[int i] { get => this[i]; set => this[i] = value; }", body);
        Assert.Contains("int this[int i] { get; set; }", body);
    }

    [Fact]
    public void AFieldReachedThroughTheBaseIsTheReferenceTheBaseAnswersWhetherLentOrRead()
    {
        var count = new Field("Count", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = ring };
        var kept = new Field("Kept", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public, IsReadonly = true }) { DeclaringType = ring };
        ring.FieldsList.AddRange([count, kept]);
        var access = new MemberAccessExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Closed(ring, UnknownType.Instance), "r"), "Count", slots.Int, member: new FieldResult(count, ring, []));
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], [], forwarded: Forwarding(ring, count, kept));

        Assert.Equal("ref ((Probe.R__Any)(object)r).__Ref_Count()", Lent(access, ByRefDirection.Ref));
        Assert.Equal("in ((Probe.R__Any)(object)r).__Ref_Count()", Lent(access, ByRefDirection.In));
        Assert.Equal("((Probe.R__Any)(object)r).__Ref_Count()", Lent(access, ByRefDirection.None));
        var body = TypeBody(ring);
        Assert.Contains("ref int R__Any.__Ref_Count() => ref this.Count;", body);
        Assert.Contains("ref int __Ref_Count();", body);
        Assert.Contains("ref readonly int R__Any.__Ref_Kept() => ref this.Kept;", body);
        Assert.Contains("ref readonly int __Ref_Kept();", body);
    }

    [Fact]
    public void AStructBindingLentWholeIsDeclaredAsTheObjectItsParametersPlaceHolds()
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var t = new LocalVariable("t", unknown);
        var binding = new LocalReferenceExpression(HandBuiltModel.Node(), t);
        var test = new TypeTestPattern(HandBuiltModel.Node(), unknown, t);
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([tag], [], copied: [t], held: [t]);

        Assert.Equal(
            "x is object and Probe.Tag__Any and Probe.Tag__Any { __Copy: object t }",
            PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), test, slots.Refinements.Bool)));
        Assert.Equal("ref t", Lent(binding, ByRefDirection.Ref));
        Assert.Equal("((Probe.Tag__Any)t).__Copy", Lent(binding, ByRefDirection.None));
    }

    [Fact]
    public void AClosingAReachedMemberYieldsIsSpelledAsTheBaseWhereALocalOrATypeArgumentInfersIt()
    {
        var unknownValue = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var yielded = slots.Closed(ring, unknownValue);
        var box = HandBuiltModel.Class("Box<>");
        box.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        using var routes = Routed([], []);

        using(SlotBases.Enter([ring], []))
        {
            Assert.Equal("Probe.R__Any", TypeNameEmitter.Emit(yielded));
            Assert.Equal("dynamic", TypeNameEmitter.Emit(slots.Closed(box, yielded)));
        }

        using(SlotBases.Enter([], []))
        {
            Assert.Equal("dynamic", TypeNameEmitter.Emit(yielded));
        }
    }

    [Fact]
    public void AClosingReachedNestedInAnArrayOrATypeArgumentRoutesItsDeclarationSoTheOuterTypeIsSpelledStatically()
    {
        var unknownValue = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var box = HandBuiltModel.Class("Box<>");
        box.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var boxed = slots.Closed(box, slots.Closed(ring, unknownValue));
        var tags = slots.Closed(slots.Array, slots.Closed(tag, unknownValue), unknownValue);
        var reads = SlotRoutes.Nested(HandBuiltRefinements.Local(boxed, "w")).Concat(SlotRoutes.Nested(HandBuiltRefinements.Local(tags, "ts"))).ToList();
        using var routes = Routed([(ring, [slots.Literal(3)]), (tag, [slots.Literal(3)])], reads);

        using(SlotBases.Enter([ring, tag], []))
        {
            Assert.True(SlotRoutes.IsValueRouted(ring.TypeParametersList[0]));
            Assert.True(SlotRoutes.IsValueRouted(tag.TypeParametersList[0]));
            Assert.Equal("Probe.Box<Probe.R>", TypeNameEmitter.Emit(boxed));
            Assert.Equal("Probe.Tag<Anchor_Integral_Min_Max>[]", TypeNameEmitter.Emit(tags));
        }
    }

    [Fact]
    public void ALocalTypedWithAStructsAnsweredClosingIsReadAsACopyAndReachedInItsOwnBox()
    {
        var unknownValue = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var s = new LocalVariable("s", slots.Closed(tag, unknownValue));
        var u = new LocalVariable("u", slots.Closed(tag, UnknownType.Instance));
        var read = new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), s), "Id", slots.Int, member: new FieldResult(id, tag, []));
        var write = new AssignmentExpression(HandBuiltModel.Node(), read, HandBuiltModel.Literal(slots.Int, 5), slots.Int);
        var copied = new AssignmentExpression(
            HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), s), new LocalReferenceExpression(HandBuiltModel.Node(), u), s.Type);
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([tag], [], forwarded: Forwarding(tag, id));

        Assert.Equal("s.__Copy", PropertyPatternEmissionTests.Emit(new LocalReferenceExpression(HandBuiltModel.Node(), s)));
        Assert.Equal("u.__Copy", PropertyPatternEmissionTests.Emit(new LocalReferenceExpression(HandBuiltModel.Node(), u)));
        Assert.Equal("((Probe.Tag__Any)(object)s).__Ref_Id() = 5", PropertyPatternEmissionTests.Emit(write));
        Assert.Equal("s = u.__Copy", PropertyPatternEmissionTests.Emit(copied));
    }

    [Fact]
    public void AWrittenClosingHoldingUnknownIsSpelledAsTheBaseWhereItsDeclarationHasOneAndAsDynamicInsideATypeArgument()
    {
        var unknownValue = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var box = HandBuiltModel.Class("Box<>");
        box.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        using var routes = Routed([], []);

        using(SlotBases.Enter([tag, ring], []))
        {
            Assert.Equal("Probe.Tag__Any", TypeNameEmitter.Emit(unknown));
            Assert.Equal("Probe.R__Any", TypeNameEmitter.Emit(slots.Closed(ring, UnknownType.Instance)));
            Assert.Equal("Probe.Tag__Any[]", TypeNameEmitter.Emit(slots.Closed(slots.Array, unknown, unknownValue)));
            Assert.Equal("dynamic", TypeNameEmitter.Emit(slots.Closed(box, unknown)));
        }

        using(SlotBases.Enter([], []))
        {
            Assert.Equal("dynamic", TypeNameEmitter.Emit(unknown));
        }
    }

    [Fact]
    public void AStructElementHeldAsTheBaseIsReadAsACopyAndWrittenLentOrReachedInItsOwnBox()
    {
        var unknownValue = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var a = HandBuiltRefinements.Local(slots.Closed(slots.Array, unknown, unknownValue), "a");
        var rs = HandBuiltRefinements.Local(slots.Closed(slots.Array, slots.Closed(ring, UnknownType.Instance), unknownValue), "rs");
        var u = new LocalVariable("u", unknown);
        var first = new IndexExpression(HandBuiltModel.Node(), a, HandBuiltModel.Literal(slots.Int, 0), unknown);
        var second = new IndexExpression(HandBuiltModel.Node(), a, HandBuiltModel.Literal(slots.Int, 1), unknown);
        var stored = new AssignmentExpression(HandBuiltModel.Node(), first, new LocalReferenceExpression(HandBuiltModel.Node(), u), unknown);
        var field = new MemberAccessExpression(HandBuiltModel.Node(), second, "Id", slots.Int, member: new FieldResult(id, tag, []));
        var written = new AssignmentExpression(HandBuiltModel.Node(), field, HandBuiltModel.Literal(slots.Int, 6), slots.Int);
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([tag, ring], [], forwarded: Forwarding(tag, id));

        Assert.Equal("a[0].__Copy", PropertyPatternEmissionTests.Emit(first));
        Assert.Equal("a[0] = u.__Copy", PropertyPatternEmissionTests.Emit(stored));
        Assert.Equal("ref a[1]", Lent(second, ByRefDirection.Ref));
        Assert.Equal("((Probe.Tag__Any)(object)a[1]).__Ref_Id() = 6", PropertyPatternEmissionTests.Emit(written));
        Assert.Equal("rs[0]", PropertyPatternEmissionTests.Emit(new IndexExpression(HandBuiltModel.Node(), rs, HandBuiltModel.Literal(slots.Int, 0), slots.Closed(ring, UnknownType.Instance))));
    }

    private static Dictionary<MemberType, IReadOnlyList<Forwarded>> Forwarding(MemberType type, params object[] members)
    {
        return new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance) { [type] = [.. members.Select(member => new Forwarded(member, null))] };
    }

    private static string Lent(Expression argument, ByRefDirection direction)
    {
        var modifier = direction == ByRefDirection.None
            ? default
            : new ParameterModifier(direction == ByRefDirection.In, true, OwnershipKind.Unrestricted, direction);
        var writer = new CSharpWriter();
        BodyEmitter.EmitArguments([argument], [new Parameter("slot", argument.Type, modifier)], null, writer, new DiagnosticBag());
        return writer.ToString();
    }

    [Fact]
    public void OverloadsOverTwoLiteralClosingsStayDistinctWhereAClosingOfUnknownIsOnlyPassed()
    {
        var program = new ClassType("Program", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var three = new Method("Name", slots.Int, [new Parameter("r", slots.Closed(ring, slots.Literal(3)))], default) { DeclaringType = program, Scope = program.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var four = new Method("Name", slots.Int, [new Parameter("r", slots.Closed(ring, slots.Literal(4)))], default) { DeclaringType = program, Scope = program.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var passed = new Method("Pass", slots.Int, [new Parameter("r", slots.Closed(ring, UnknownType.Instance))], default) { DeclaringType = program, Scope = program.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        program.MethodsList.AddRange([three, four, passed]);
        using var routes = Routed([(ring, [slots.Literal(3)]), (ring, [slots.Literal(4)]), (ring, [UnknownType.Instance])], []);
        using var names = OverloadNames.Enter([program.MethodsList]);

        Assert.False(SlotRoutes.IsValueRouted(ring.TypeParametersList[0]));
        Assert.Null(OverloadNames.Of(three));
        Assert.Null(OverloadNames.Of(four));
    }

    [Fact]
    public void OverloadsOverTwoLiteralClosingsStayDistinctBesideATestAgainstAClosingOfUnknown()
    {
        var program = new ClassType("Program", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var three = new Method("Name", slots.Int, [new Parameter("r", slots.Closed(ring, slots.Literal(3)))], default) { DeclaringType = program, Scope = program.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var four = new Method("Name", slots.Int, [new Parameter("r", slots.Closed(ring, slots.Literal(4)))], default) { DeclaringType = program, Scope = program.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var passed = new Method("Pass", slots.Int, [new Parameter("r", slots.Closed(ring, UnknownType.Instance))], default) { DeclaringType = program, Scope = program.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        program.MethodsList.AddRange([three, four, passed]);
        var test = new TypeTestPattern(HandBuiltModel.Node(), slots.Closed(ring, UnknownType.Instance), null);
        using var routes = Routed([(ring, [slots.Literal(3)]), (ring, [slots.Literal(4)]), (ring, [UnknownType.Instance])], SlotRoutes.Unspelled(test));
        using var names = OverloadNames.Enter([program.MethodsList]);

        Assert.False(SlotRoutes.IsValueRouted(ring.TypeParametersList[0]));
        Assert.Null(OverloadNames.Of(three));
        Assert.Null(OverloadNames.Of(four));
    }

    private static Dictionary<MemberType, IReadOnlyList<Aggregate>> Aggregated(MemberType type, params ConstructedType[] closings)
    {
        return new Dictionary<MemberType, IReadOnlyList<Aggregate>>(ReferenceEqualityComparer.Instance) { [type] = [new Aggregate((AbstractType)closings[0].Definition, closings)] };
    }

    private List<string> TypeBody(MemberType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(slots.Refinements.Built.Model, diagnostics), slots.Refinements.Built.Model.VariadicUses, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join("\n", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}