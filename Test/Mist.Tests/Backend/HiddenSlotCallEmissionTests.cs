using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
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
                internal static int Add0<Self>(ref Self receiver, int by)
                    where Self : IParent, allows ref struct
                {
                    return receiver.Add(by);
                }
            }
            """, Relays());
    }

    [Fact]
    public void AnArgumentThatMayRebindTheReceiverFollowsACopyOfAReference()
    {
        using var relaying = HiddenSlotRelays.Enter();
        var next = new Method("Next", built.Type("Int32"), [], Public with { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        var argument = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), next), [], next.ReturnType, next, null);

        Assert.Equal("Hidden_Probe_IParent.AddCaptured0(ref held, held, Next())", Rendered(Call(Bounded(), argument)));
        Assert.Contains("return (typeof(Self).IsValueType ? ref receiver : ref captured).Add(by);", Relays(), StringComparison.Ordinal);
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

    private Method Method(AbstractType owner, string parameter)
    {
        var method = new Method("Add", built.Type("Int32"), [new Parameter("by", built.Type(parameter))], Public) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }

    private InvocationExpression Call(IMistType receiver, Expression argument)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Held(receiver), selected.Name, selected.ReturnType),
            [argument], selected.ReturnType, selected, null);
    }
}