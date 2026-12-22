using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// What <see cref="ClosingWitnesses"/> refuses in a CLR generic once it has decided the witnesses
/// (runtime-dependent-values design, <em>Identity by value: a closing as a type argument</em>): a struct that keeps
/// the witness of a value-routed closing, since a zeroed one has none, however deep a struct holds it.
/// </summary>
[Trait("Tier", "2")]
public sealed class WitnessedStructRefusalTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly StructType tester;
    private readonly ClassType list;

    public WitnessedStructRefusalTests()
    {
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        tester = HandBuiltModel.Struct("Tester<>");
        var t = new TypeParameter("T", 0, tester.Scope, tester);
        tester.TypeParametersList.Add(t);
        var test = new IsPatternExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), new TypeTestPattern(HandBuiltModel.Node(), t, binding: null), slots.Refinements.Bool);
        tester.MethodsList.Add(new Method("Is", slots.Refinements.Bool, [new Parameter("x", UnknownType.Instance)], new MemberModifiers())
        {
            DeclaringType = tester,
            Scope = tester.Scope,
            Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(test)),
        });
        list = HandBuiltModel.Class("List<>");
        list.Modifiers = new MemberModifiers { IsIntrinsic = true };
        list.TypeParametersList.Add(new TypeParameter("E", 0, list.Scope, list));
    }

    [Theory]
    [InlineData("direct", "Tester<Ring<5>>")]
    [InlineData("field", "Holder")]
    [InlineData("inherited field", "Derived")]
    [InlineData("tuple", "(Tester<Ring<5>>, int)")]
    public void AClrGenericRefusesAStructThatKeepsTheWitnessOfAClosing(string kept, string argument)
    {
        var witnessed = slots.Closed(tester, slots.Closed(ring, slots.Literal(5)));
        var holder = HandBuiltModel.Struct("Holder");
        holder.FieldsList.Add(new Field("tester", witnessed, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = holder });
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = holder;

        var refused = Assert.Single(Refuse(kept switch
        {
            "direct" => witnessed,
            "field" => holder,
            "inherited field" => derived,
            _ => new TupleType([witnessed, slots.Int]),
        }));

        Assert.Equal("MIST0502", refused.Number.Value);
        Assert.StartsWith($"'{argument}' cannot fill 'E' of 'List': it mentions 'Ring<5>', ", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AClrGenericAdmitsAClassClosingAndAStructWhoseWitnessNoClosingFills()
    {
        _ = slots.Closed(tester, slots.Closed(ring, slots.Literal(5)));

        Assert.Empty(Refuse(slots.Closed(ring, slots.Literal(5))));
        Assert.Empty(Refuse(slots.Closed(tester, slots.Int)));
    }

    [Theory]
    [InlineData("field", "Holder")]
    [InlineData("inherited field", "Derived")]
    [InlineData("tuple", "(Holder, int)")]
    public void AMistGenericThatFillsAClrGenericRefusesAStructThatHoldsAWitnessedOne(string kept, string argument)
    {
        var holder = Holding(HandBuiltModel.Struct("Holder"), slots.Closed(tester, slots.Closed(ring, slots.Literal(5))));
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = holder;
        var box = Generic(HandBuiltModel.Class("Box<>"));
        _ = Holding(box, slots.Closed(list, box.TypeParametersList[0]));

        var refused = Assert.Single(Refuse(slots.Closed(box, kept switch
        {
            "field" => holder,
            "inherited field" => derived,
            _ => new TupleType([holder, slots.Int]),
        }), box));

        Assert.Equal("MIST0502", refused.Number.Value);
        Assert.StartsWith($"'{argument}' cannot fill 'T' of 'Box': it mentions 'Ring<5>', ", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMistGenericThatFillsAClrGenericAdmitsAStructThatHoldsNoWitness()
    {
        var witnessed = slots.Closed(tester, slots.Closed(ring, slots.Literal(5)));
        var plain = Holding(HandBuiltModel.Struct("Plain"), slots.Closed(tester, slots.Int));
        var reference = Holding(HandBuiltModel.Class("Reference"), witnessed);
        var box = Generic(HandBuiltModel.Class("Box<>"));
        _ = Holding(box, slots.Closed(list, box.TypeParametersList[0]));

        Assert.Empty(Refuse(slots.Closed(box, plain), box));
        Assert.Empty(Refuse(slots.Closed(box, reference), box));
    }

    [Theory]
    [InlineData("holder")]
    [InlineData("closing")]
    public void MistGenericsThatGrowTheArgumentOfEachOtherAreJudgedToAnEnd(string filled)
    {
        var closing = slots.Closed(ring, slots.Literal(5));
        var holder = Holding(HandBuiltModel.Struct("Holder"), slots.Closed(tester, closing));
        var wrap = Generic(HandBuiltModel.Struct("Wrap<>"));
        _ = Holding(wrap, wrap.TypeParametersList[0]);
        var node = Generic(HandBuiltModel.Class("Node<>"));
        var ping = Generic(HandBuiltModel.Class("Ping<>"));
        var pong = Generic(HandBuiltModel.Class("Pong<>"));
        _ = Holding(ping, slots.Closed(list, slots.Closed(node, ping.TypeParametersList[0])));
        _ = Holding(ping, slots.Closed(pong, slots.Closed(wrap, ping.TypeParametersList[0])));
        _ = Holding(pong, slots.Closed(ping, slots.Closed(wrap, pong.TypeParametersList[0])));

        Assert.Empty(Refuse(slots.Closed(ping, filled == "holder" ? holder : closing), wrap, node, ping, pong));
    }

    private static T Generic<T>(T type)
        where T : ConcreteType
    {
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        return type;
    }

    private static T Holding<T>(T type, IMistType held)
        where T : ConcreteType
    {
        type.FieldsList.Add(new Field($"held{type.FieldsList.Count}", held, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = type });
        return type;
    }

    private IReadOnlyList<Diagnostic> Refuse(IMistType argument)
    {
        return Refuse(slots.Closed(list, argument), declared: []);
    }

    private IReadOnlyList<Diagnostic> Refuse(IMistType constructed, params ConcreteType[] declared)
    {
        var model = slots.Refinements.Built.Model;
        var program = HandBuiltModel.Class("Program");
        var created = new NewExpression(HandBuiltModel.Node(), constructed, [], null, [], null);
        program.MethodsList.Add(new Method("Main", slots.Int, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = program,
            Scope = program.Scope,
            Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(created)),
        });
        var unit = new CompilationUnit { SourcePath = "Program.mist" };
        unit.Types.AddRange([tester, .. declared, program]);
        var self = model.SelfAssembly ?? model.AddSelfAssembly("App", isLibrary: true);
        self.CompilationUnits.Clear();
        self.CompilationUnits.Add(unit);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var diagnostics = new DiagnosticBag();

        ClosingWitnesses.Enter(model, diagnostics).Dispose();

        return diagnostics.ToImmutableArray();
    }
}