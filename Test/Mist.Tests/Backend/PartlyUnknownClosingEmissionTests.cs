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
/// design, <em>Two routes</em>, Requirement 9.7): a test against it names the declaration's nominal base and
/// checks a literal slot through the base's getter, a read through it is that getter, the class and the
/// abstract declare and answer the base, and a closing that is only passed leaves the declaration on the
/// carrier route.
/// </summary>
[Trait("Tier", "2")]
public sealed class PartlyUnknownClosingEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType pair;
    private readonly ClassType ring;
    private readonly AbstractType sized;

    public PartlyUnknownClosingEmissionTests()
    {
        pair = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("P<,>"), "A", slots.Int);
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int });
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("R<>"), "Capacity", slots.Int);
        sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);

        foreach(var type in new MemberType[] { pair, ring, sized })
        {
            type.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
            TypeParameterDomainResolver.ProjectValues(type);
        }
    }

    private IDisposable Routed(IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings, IEnumerable<TypeParameter> reads)
    {
        return SlotRoutes.Enter(SlotRoutes.Discover(closings, reads, [pair, ring, sized]));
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
        Assert.Equal("x is Probe.P__Any", Is(slots, unknowns, null));
    }

    [Fact]
    public void ATestAgainstAClosingWithALiteralSlotChecksThatSlotThroughTheBasesGetter()
    {
        var three = slots.Closed(pair, UnknownType.Instance, slots.Literal(3));
        using var routes = Routed([(pair, three.TypeArguments)], SlotRoutes.Unspelled(new TypeTestPattern(HandBuiltModel.Node(), three, null)));
        using var bases = SlotBases.Enter([pair], [pair]);

        Assert.Equal("x is Probe.P__Any { __B: 3 }", Is(slots, three, null));
        Assert.Equal("x is Probe.P__Any { __B: 3 } p", Is(slots, three, "p"));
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
    public void AnAbstractExtendsItsBaseAndAnswersTheGetterForEveryImplementingType()
    {
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([sized], [sized]);

        var body = TypeBody(sized);

        Assert.Contains("public interface ISized<TN> : ISized__Any", body);
        Assert.Contains("int ISized__Any.__N => ((int)TN.Value);", body);
        Assert.Contains("public interface ISized__Any", body);
        Assert.Contains("int __N { get; }", body);
    }

    [Fact]
    public void ABaseWhoseGettersNoTestNeedsDeclaresNone()
    {
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([sized], []);

        var body = TypeBody(sized);

        Assert.Contains("public interface ISized<TN> : ISized__Any", body);
        Assert.Contains("public interface ISized__Any", body);
        Assert.DoesNotContain("int ISized__Any.__N => ((int)TN.Value);", body);
        Assert.DoesNotContain("int __N { get; }", body);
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