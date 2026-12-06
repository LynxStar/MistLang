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
/// the base, a member reached through it keeps the types Mist gave its argument and its result, a struct's
/// binding is a copy, a field reached through it and the binding itself are lent by location, and a closing that is only passed leaves the declaration on the carrier route.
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
    public void AStructBindingIsACopyOfTheTestedValueAndIsReadAsOneEverywhereButAsItsOwnReceiver()
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var t = new LocalVariable("t", unknown);
        var test = new TypeTestPattern(HandBuiltModel.Node(), unknown, t);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), t);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Id", slots.Int, member: new FieldResult(id, tag, []));
        var write = new AssignmentExpression(HandBuiltModel.Node(), read, HandBuiltModel.Literal(slots.Int, 5), slots.Int);
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([tag], [], copied: [t]);

        Assert.Equal(
            "x is object and Probe.Tag__Any and Probe.Tag__Any { __Copy: var t }",
            PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), test, slots.Refinements.Bool)));
        Assert.Equal("t.__Copy", PropertyPatternEmissionTests.Emit(new LocalReferenceExpression(HandBuiltModel.Node(), t)));
        Assert.Equal("((int)((dynamic)t).Id)", PropertyPatternEmissionTests.Emit(read));
        Assert.Equal("((dynamic)t).Id = 5", PropertyPatternEmissionTests.Emit(write));
        Assert.Contains("Tag__Any Tag__Any.__Copy => this;", TypeBody(tag));
        Assert.Contains("Tag__Any __Copy { get; }", TypeBody(tag));
    }

    [Fact]
    public void ACallReachedThroughTheBaseTakesALambdaAsItsParametersDelegateAndGivesItsResultItsMistType()
    {
        var function = new FunctionType([slots.Int], slots.Int);
        var apply = new Method("Apply", slots.Int, [new Parameter("f", function)], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = ring };
        var unknown = slots.Closed(ring, UnknownType.Instance);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(unknown, "r"), "Apply", slots.Int);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [new LocalVariable("n", slots.Int)], HandBuiltModel.Literal(slots.Int, 1), null, false, function);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [lambda], slots.Int, apply, [function]);
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], []);

        Assert.Equal("((int)((dynamic)r).Apply(((System.Func<int, int>)((int n) => 1))))", PropertyPatternEmissionTests.Emit(call));
    }

    [Fact]
    public void AValueOfTheBaseEntersAPlaceOfAnotherTypeThroughObjectAndAnIndexerIsReachedOnTheObject()
    {
        var foo = new AbstractType("IFoo", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var unknown = slots.Closed(ring, UnknownType.Instance);
        var r = HandBuiltRefinements.Local(unknown, "r");
        var index = new IndexExpression(HandBuiltModel.Node(), r, HandBuiltModel.Literal(slots.Int, 2), slots.Int);
        var written = new AssignmentExpression(HandBuiltModel.Node(), index, HandBuiltModel.Literal(slots.Int, 4), slots.Int);
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], []);

        var writer = new CSharpWriter();
        BodyEmitter.EmitEntering(r, foo, writer, new DiagnosticBag());

        Assert.Equal("((IFoo)(object)r)", writer.ToString());
        Assert.Equal("((int)((dynamic)r)[2])", PropertyPatternEmissionTests.Emit(index));
        Assert.Equal("((dynamic)r)[2] = 4", PropertyPatternEmissionTests.Emit(written));
    }

    [Fact]
    public void AFieldReachedThroughTheBaseIsLentByTheReferenceTheBaseAnswersAndPassedByValueAsARead()
    {
        var count = new Field("Count", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = ring };
        ring.FieldsList.Add(count);
        var access = new MemberAccessExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Closed(ring, UnknownType.Instance), "r"), "Count", slots.Int, member: new FieldResult(count, ring, []));
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], [], located: [count]);

        Assert.Equal("ref ((Probe.R__Any)(object)r).__Ref_Count()", Lent(access, ByRefDirection.Ref));
        Assert.Equal("in ((Probe.R__Any)(object)r).__Ref_Count()", Lent(access, ByRefDirection.In));
        Assert.Equal("((int)((dynamic)r).Count)", Lent(access, ByRefDirection.None));
        var body = TypeBody(ring);
        Assert.Contains("ref int R__Any.__Ref_Count() => ref Count;", body);
        Assert.Contains("ref int __Ref_Count();", body);
    }

    [Fact]
    public void AStructBindingLendsItsFieldFromItsOwnBoxAndItselfAsTheObjectItsParametersPlaceHolds()
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var t = new LocalVariable("t", unknown);
        var binding = new LocalReferenceExpression(HandBuiltModel.Node(), t);
        var field = new MemberAccessExpression(HandBuiltModel.Node(), binding, "Id", slots.Int, member: new FieldResult(id, tag, []));
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([tag], [], copied: [t], located: [id]);

        Assert.Equal("ref ((Probe.Tag__Any)(object)t).__Ref_Id()", Lent(field, ByRefDirection.Ref));
        Assert.Equal("ref System.Runtime.CompilerServices.Unsafe.As<Probe.Tag__Any, object>(ref t)", Lent(binding, ByRefDirection.Ref));
        Assert.Equal("t.__Copy", Lent(binding, ByRefDirection.None));
        var body = TypeBody(tag);
        Assert.Contains("ref int Tag__Any.__Ref_Id() => ref System.Runtime.CompilerServices.Unsafe.AsRef(in Id);", body);
        Assert.Contains("ref int __Ref_Id();", body);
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
        var diagnostics = new DiagnosticBag();

        ValueRouteEmitter.Report(program, diagnostics);

        Assert.False(SlotRoutes.IsValueRouted(ring.TypeParametersList[0]));
        Assert.Empty(diagnostics.ToImmutableArray());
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
        var diagnostics = new DiagnosticBag();

        ValueRouteEmitter.Report(program, diagnostics);

        Assert.False(SlotRoutes.IsValueRouted(ring.TypeParametersList[0]));
        Assert.Empty(diagnostics.ToImmutableArray());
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