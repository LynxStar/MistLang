using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// Which type arguments <see cref="SlotSensitivity"/> refuses for the type they fill an associated type with.
/// </summary>
[Trait("Tier", "2")]
public sealed class AssociatedSlotRefusalTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType cell;
    private readonly TypeParameter n;
    private readonly TypeParameter capacity;
    private readonly ClassType list;
    private readonly AbstractType source = new("ISource", "Probe", new Scope(null), null, null);
    private readonly TypeSlot item;
    private readonly Method rent;
    private readonly TypeParameter t;
    private readonly AssociatedType projected;

    public AssociatedSlotRefusalTests()
    {
        cell = Cell(slots, out n);
        capacity = slots.Dependent("Capacity");
        list = HandBuiltModel.Class("List<>");
        list.Modifiers = new MemberModifiers { IsIntrinsic = true };
        list.TypeParametersList.Add(new TypeParameter("E", 0, list.Scope, list));
        item = new TypeSlot("Item", 0, source.Scope, source);
        source.TypeSlotsList.Add(item);
        (rent, t) = Constrained("Rent");
        projected = Projected(t);
    }

    [Fact]
    public void AClrGenericFilledThroughAnAssociatedTypeRefusesTheArgumentThatFillsItWithAValueRoutedStruct()
    {
        var refused = Assert.Single(Refuse(New(slots.Closed(list, projected)), Call(rent, Filling("Cells", Unanchored()))));

        Assert.Equal("MIST0502", refused.Number.Value);
        Assert.StartsWith("'Cells' cannot fill 'T' of 'Rent': ", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            "'Rent' passes a type that mentions 'T.Item', which is 'Cell<Capacity>' here, to a CLR generic, whose body no description of the closing reaches "
            + "and which may hand back a zeroed value.",
            refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRefusalFollowsAForwardedReceiverAndAForwardedAssociatedType()
    {
        var (outer, u) = Constrained("Outer");
        var helper = Static("Helper", slots.Int);
        var v = new TypeParameter("V", 0, new Scope(null), null) { DeclaringMethod = helper };
        helper.TypeParametersList.Add(v);

        var refused = Assert.Single(Refuse(
            New(slots.Closed(list, v)), Call(helper, projected), Call(rent, u), Call(outer, Filling("Cells", Unanchored()))));

        Assert.StartsWith("'Cells' cannot fill 'T' of 'Outer': ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("passes a type that mentions 'T.Item' to 'V' of 'Helper', which", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnArgumentThatFillsItWithATypeWhoseZeroIsValidIsAdmitted()
    {
        Assert.Empty(Refuse(New(slots.Closed(list, projected)), Call(rent, Filling("Ints", slots.Int)), Call(rent, Filling("Sevens", slots.Closed(cell, slots.Literal(7))))));
    }

    [Fact]
    public void AnAssociatedTypeThatReachesNoClrGenericAdmitsTheClosing()
    {
        var literal = new TypeLiteralExpression(HandBuiltModel.Node(), projected, slots.Refinements.Built.Type("Type"));

        Assert.Empty(Refuse(literal, Call(rent, Filling("Cells", Unanchored()))));
    }

    private ConstructedType Unanchored()
    {
        return slots.Closed(cell, capacity);
    }

    private (Method Method, TypeParameter Parameter) Constrained(string name)
    {
        var method = Static(name, slots.Int);
        var parameter = new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = method };
        parameter.ConstraintsList.Add(new TypeConstraint(source));
        method.TypeParametersList.Add(parameter);
        return (method, parameter);
    }

    private AssociatedType Projected(TypeParameter receiver)
    {
        return slots.Refinements.Built.Interner.GetOrCreateAssociatedType(receiver, item, source, []);
    }

    private static ClassType Filling(string name, IMistType filler)
    {
        var type = HandBuiltModel.Class(name);
        type.NestedTypes.Add(new TypeAlias("Item", "Probe", type.Scope, type, null!) { AliasedType = filler });
        return type;
    }

    private static NewExpression New(IMistType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], null);
    }

    private InvocationExpression Call(Method method, IMistType argument)
    {
        slots.Refinements.Built.Model.GenericCalls.Record(method, [argument]);
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method, [argument]), [], method.ReturnType, method, []);
    }

    private IReadOnlyList<Diagnostic> Refuse(params object[] bodies)
    {
        var model = slots.Refinements.Built.Model;
        using var routes = SlotRoutes.Enter([n, capacity]);
        var diagnostics = new DiagnosticBag();

        SlotSensitivity.Discover(bodies, [], SlotSensitivity.Closings(model, bodies))
            .Report(bodies.Select(root => new SourceRoot(root, null, MistAssembly.Synthetic, null)), [], [], diagnostics);

        return diagnostics.ToImmutableArray();
    }
}