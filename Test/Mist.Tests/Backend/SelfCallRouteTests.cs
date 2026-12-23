using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// How a call or method group of an abstract's default names the closing that answers it (abstract-type-unification 15.7,
/// explicit-closing-implementations 8.5).
/// </summary>
[Trait("Tier", "2")]
public sealed class SelfCallRouteTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType sized;
    private readonly TypeParameter n;
    private readonly Method size;

    public SelfCallRouteTests()
    {
        (sized, n, size) = Sized("ISized<>", "Size");
    }

    private static MemberModifiers Public => new() { Accessibility = Accessibility.Public };

    [Fact]
    public void ABareGroupInAClasssRestatedDefaultIsReachedThroughTheClosing()
    {
        var both = Reaching(HandBuiltModel.Class("Both"), Group(receiver: null));
        using var routes = SlotRoutes.Enter([n]);

        var lines = Body(both);

        Assert.Contains(lines, line => line.Contains("() => ((Probe.ISized)this).Size(1)", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("this.Size(", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallOnAConcreteReceiverReadsTheRunTimeSlotTheTypeStores(bool structure)
    {
        var flex = (ConcreteType)HandBuiltSlots.Generic(structure ? HandBuiltModel.Struct("Flex<>") : HandBuiltModel.Class("Flex<>"), "M", slots.Int);
        var m = flex.TypeParametersList[0];
        flex.BaseAbstractTypes.Add(slots.Closed(sized, m));
        var held = slots.Closed(flex, slots.Capture(new LocalVariable("k", slots.Int)).Value);
        using var routes = SlotRoutes.Enter([n, m]);

        Assert.Equal(["o.__M"], AbstractDispatch.Values(size, HandBuiltRefinements.Local(held, "o"), enclosing: null, diagnostics: null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectedDefaultOnThisIsNamedByTheInterfaceItIsCastTo(bool group)
    {
        var told = new AbstractType("ITold", "Probe", new Scope(null), null, null) { Modifiers = Public };
        _ = Declare(told, "Size", HandBuiltModel.Literal(slots.Int, 7L));
        var both = Conforming(HandBuiltModel.Class("Both"), 1);
        both.BaseAbstractTypes.Add(told);
        var self = new ThisExpression(HandBuiltModel.Node(), both);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), self, size.Name, slots.Int), [], slots.Int, size, []) { DefaultClosing = At(1) };
        _ = Declare(both, "Self", group ? Group(self, At(1)) : call);

        var lines = Body(both);

        Assert.Contains(group ? "return ((Probe.ISized<Const_1>)this).Size;" : "return ((Probe.ISized<Const_1>)this).Size();", lines);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ASelectedDefaultOnAStructIsItsCopyForThatClosing(long picked)
    {
        var both = Conforming(HandBuiltModel.Struct("Both"), 1, 2);

        Assert.Null(QualifiedCall.ThroughSelectedDefault(both, size, At(picked)));
        Assert.Equal($"SizeǀRestatedǀProbe_ISized_Const_{picked}", QualifiedCall.Name(both, size, At(picked)));
    }

    private (AbstractType Type, TypeParameter Slot, Method Member) Sized(string name, string member)
    {
        var type = (AbstractType)HandBuiltSlots.Generic(new AbstractType(name, "Probe", new Scope(null), null, null) { Modifiers = Public }, "N", slots.Int);
        TypeParameterDomainResolver.ProjectValues(type);
        return (type, type.TypeParametersList[0], Declare(type, member, HandBuiltModel.Literal(slots.Int, 7L)));
    }

    private T Reaching<T>(T type, Expression returned)
        where T : ConcreteType
    {
        type.Modifiers = Public;
        foreach(var value in new long[] { 2, 1 })
        {
            var child = new AbstractType($"IAt{value}", "Probe", new Scope(null), null, null) { Modifiers = Public };
            child.BaseAbstractTypes.Add(At(value));
            _ = Declare(child, $"Run{value}", returned);
            type.BaseAbstractTypes.Add(child);
        }

        return type;
    }

    private T Conforming<T>(T type, params long[] values)
        where T : ConcreteType
    {
        type.Modifiers = Public;
        type.BaseAbstractTypes.AddRange(values.Select(At));
        return type;
    }

    private static Method Declare(MemberType owner, string name, Expression returned, bool isStatic = false)
    {
        var method = new Method(name, returned.Type, [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = isStatic })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = Returning(returned),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static Block Returning(Expression returned)
    {
        return HandBuiltModel.Block(new ReturnStatement(returned, returned.Type));
    }

    private FunctionReferenceExpression Group(Expression? receiver, IMistType? closing = null)
    {
        return new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, size, new FunctionType([], slots.Int)) { DefaultClosing = closing };
    }

    private ConstructedType At(long value)
    {
        return slots.Closed(sized, slots.Literal(value));
    }

    private List<string> Body(MemberType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(slots.Refinements.Built.Model, diagnostics), slots.Refinements.Built.Model.VariadicUses, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join("\n", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}