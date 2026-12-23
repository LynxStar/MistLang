using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class HiddenSlotCallEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel built = new();
    private readonly AbstractType child = new("IChild", "Probe", new Scope(null), null, null);
    private readonly Method selected;

    public HiddenSlotCallEmissionTests()
    {
        BodyEmitter.ResetTemporaries();
        var parent = new AbstractType("IParent", "Probe", new Scope(null), null, null);
        child.BaseAbstractTypes.Add(parent);
        selected = Method(parent, "Int32");
        _ = Method(child, "Int64");
    }

    [Fact]
    public void ACallIsRelayedThroughAParameterOnlyTheParentBounds()
    {
        using var relaying = HiddenSlotRelays.Enter();

        Assert.Equal("Hidden_Probe_IParent.Add0(ref held, 1)", Rendered(Call(Bounded(), Literal())));
        Assert.Equal(
            """
            private static class Hidden_Probe_IParent
            {
                internal static int Add0<Self>(scoped ref Self receiver, int by)
                    where Self : IParent, allows ref struct
                {
                    return receiver.Add(by);
                }
            }
            """, Relays());
    }

    [Fact]
    public void AnArgumentThatMayRebindTheReceiverFollowsAHeldReference()
    {
        using var relaying = HiddenSlotRelays.Enter();
        var next = new Method("Next", built.Type("Int32"), [], Public with { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        var argument = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), next), [], next.ReturnType, next, null);

        Assert.Equal("Hidden_Probe_IParent.Add0(ref Hidden_Probe_IParent.Held1(ref held, out var __e1), Next())", Rendered(Call(Bounded(), argument)));

        var cell = HandBuiltModel.Class("Cell");
        var get = new Method("Get", cell, [], Public with { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        var got = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), get), [], cell, get, null);
        var bounded = Bounded();
        var field = new Field("Value", bounded, OwnershipKind.Owned, default) { DeclaringType = cell };
        Assert.StartsWith("Hidden_Probe_IParent.Add0(ref Hidden_Probe_IParent.Held1(ref Get().Value, out var ",
            Rendered(Call(new MemberAccessExpression(HandBuiltModel.Node(), got, "Value", bounded, member: new FieldResult(field, cell, [])), argument)), StringComparison.Ordinal);
    }

    [Fact]
    public void AnArgumentThatAwaitsFollowsTheLocationAndTheReferenceReadThere()
    {
        using var relaying = HiddenSlotRelays.Enter();
        var later = new Method("Later", built.Type("Int32"), [], Public with { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        built.Model.TaskDrops.RecordDrop(later);
        var argument = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), later), [], later.ReturnType, later, null);
        using var promoting = AsyncPromotion.Enter(built.Model);

        Assert.Equal("Hidden_Probe_IParent.AddSuspended0(true, ref held, (held is var __e2 ? __e2 : default!), await Later())", Rendered(Call(Bounded(), argument)));
        Assert.Contains("static int AddSuspended0<Self>(bool bound, ref readonly Self receiver, Self held, int by)", Relays(), StringComparison.Ordinal);
    }

    [Fact]
    public void AReferenceTypeParameterIsCastToTheParent()
    {
        using var relaying = HiddenSlotRelays.Enter();

        Assert.Equal("((IParent)held).Add(1)", Rendered(Call(Bounded(new KeywordConstraint(TypeParameterConstraintKind.Class)), Literal())));
        Assert.Equal("", Relays());
    }

    [Fact]
    public void AMethodGroupIsTakenFromTheParent()
    {
        var function = new FunctionType([built.Type("Int32")], built.Type("Int32"));

        Assert.Equal("((IParent)held).Add", Rendered(new FunctionReferenceExpression(HandBuiltModel.Node(), Held(Bounded()), selected, function)));
    }

    // abstract ISource<V> { type Item; int Add(int by); }   Value<V> : ISource<V> { type Item = V; int Add(int by); int Add(long by); }
    [Theory]
    [InlineData(false, "((Probe.ISource<int, int>)held).Add(1)", "")]
    [InlineData(true, "Hidden_Probe_ISourceInt32Int32.Add0(ref held, 1)", "where Self : Probe.ISource<int, int>, allows ref struct")]
    public void ACopyReachesTheClosingAtItsArgumentsOwnFillers(bool structure, string call, string bound)
    {
        var source = new AbstractType("ISource", "Probe", new Scope(null), null, null);
        _ = DeclarationFragments.Parameter(source, new Scope(null), "V");
        source.TypeSlotsList.Add(new TypeSlot("Item", 0, source.Scope, source));
        var slot = Method(source, "Int32");
        ConcreteType definition = structure ? HandBuiltModel.Struct("Value") : HandBuiltModel.Class("Value");
        var own = DeclarationFragments.Parameter(definition, new Scope(null), "V");
        definition.BaseAbstractTypes.Add(new ConstructedType(source, [own]));
        definition.NestedTypes.Add(new TypeAlias("Item", "Probe", definition.Scope, definition, null!) { AliasedType = own });
        _ = Method(definition, "Int32");
        _ = Method(definition, "Int64");
        var item = new TypeParameter("T", 0, new Scope(null), declaringType: null);
        item.ConstraintsList.Add(new TypeConstraint(new ConstructedType(source, [built.Type("Int32")])));
        using var relaying = HiddenSlotRelays.Enter();
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [new ConstructedType(definition, [built.Type("Int32")])]));

        var access = new MemberAccessExpression(HandBuiltModel.Node(), Held(item), "Add", slot.ReturnType);
        Assert.Equal(call, Rendered(new InvocationExpression(HandBuiltModel.Node(), access, [Literal()], slot.ReturnType, slot, null)));
        Assert.Contains(bound, Relays(), StringComparison.Ordinal);
    }

    [Fact]
    public void ACopysConditionalCallOnAStructReachesTheClosingOnItsPresentValue()
    {
        var argument = HandBuiltModel.Struct("Value");
        argument.BaseAbstractTypes.Add(child);
        _ = Method(argument, "Int32");
        _ = Method(argument, "Int64");
        var item = Bounded();
        using var relaying = HiddenSlotRelays.Enter();
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [argument]));

        var held = Held(new UnionType([item, built.Type("Void")]));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), held, "Add", selected.ReturnType, isConditional: true);
        var rendered = Rendered(new InvocationExpression(HandBuiltModel.Node(), access, [Literal()], new UnionType([selected.ReturnType, built.Type("Void")]), selected, null));
        Assert.Contains("PresentPayload(ref held)", rendered, StringComparison.Ordinal);
        Assert.Contains("Hidden_Probe_IParent.Add0(ref __e1[0], 1)", rendered, StringComparison.Ordinal);
    }

    private static string Relays()
    {
        var writer = new CSharpWriter();
        HiddenSlotRelays.Emit(writer);
        return writer.ToString().Replace("\u01c0", "", StringComparison.Ordinal).Trim();
    }

    private static string Rendered(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag()).Replace("\u01c0", "", StringComparison.Ordinal);
    }

    private static LocalReferenceExpression Held(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", type));
    }

    private LiteralExpression Literal()
    {
        return HandBuiltModel.Literal(built.Type("Int32"), 1L);
    }

    private TypeParameter Bounded(params TypeParameterConstraint[] constraints)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), declaringType: null);
        parameter.ConstraintsList.AddRange([.. constraints, new TypeConstraint(child)]);
        return parameter;
    }

    private Method Method(MemberType owner, string parameter)
    {
        var method = new Method("Add", built.Type("Int32"), [new Parameter("by", built.Type(parameter))], Public) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }

    private InvocationExpression Call(IMistType receiver, Expression argument)
    {
        return Call(Held(receiver), argument);
    }

    private InvocationExpression Call(Expression receiver, Expression argument)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, selected.Name, selected.ReturnType),
            [argument], selected.ReturnType, selected, null);
    }
}