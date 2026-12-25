using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class ConvertedViewCopyTests
{
    private static readonly MemberModifiers Static = new() { Accessibility = Accessibility.Public, IsStatic = true };

    [Theory]
    [InlineData("a static", "a derived class", true)]
    [InlineData("a static", "unknown", true)]
    [InlineData("a static", "a method's parameter", true)]
    [InlineData("a static", "a number", false)]
    [InlineData("a static", "nothing", false)]
    [InlineData("a static of its parameter", "a derived class", true)]
    [InlineData("a field", "a derived class", false)]
    [InlineData("a field", "unknown", false)]
    public void AClassIsCopiedWhereAnotherClosingCouldShareItsStatics(string kept, string other, bool copied)
    {
        _ = Keep(parent, kept == "a static of its parameter" ? parent.TypeParametersList[0] : slots.Int, kept == "a field" ? default : Static);
        _ = slots.Closed(parent, view);
        _ = other switch
        {
            "a derived class" => Derived(parent),
            "unknown" => slots.Closed(parent, UnknownType.Instance),
            "a method's parameter" => slots.Closed(parent, Inferring(HandBuiltModel.Class("Tool")).TypeParametersList[0]),
            "a number" => slots.Closed(parent, slots.Int),
            _ => default(IMistType),
        };

        Assert.Equal(copied, Copied(parent));
    }

    [Fact]
    public void AClassStaysGenericWithItsStaticsWhereACopyCannotStandInForIt()
    {
        _ = Keep(parent, slots.Int, Static);
        Hold("an extension over it", Derived(parent));

        Assert.False(Copied(parent));
    }

    [Fact]
    public void AClassIsCopiedWithTheBaseThatKeepsItsStatics()
    {
        var shop = Generic("Shop<>", parent);
        _ = Keep(parent, slots.Int, Static);
        _ = slots.Closed(shop, view);

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.True(UnionSpecialization.Specializes(parent));
        Assert.True(UnionSpecialization.Specializes(shop));
    }

    [Fact]
    public void AStructIsCopiedWhereAnotherClosingSharesItsStatics()
    {
        var cell = GenericStruct();
        unit.Types.Add(cell);
        _ = slots.Refinements.Built.Model.RegisterType(cell);
        _ = Keep(cell, slots.Int, Static);
        _ = slots.Closed(cell, view);
        _ = slots.Closed(cell, UnknownType.Instance);

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.True(UnionSpecialization.Specializes(cell));
    }

    [Fact]
    public void AMethodReachingTheStaticsThroughItsOwnParameterIsCopiedWithTheClass()
    {
        var tool = HandBuiltModel.Class("Tool");
        unit.Types.Add(tool);
        _ = slots.Refinements.Built.Model.RegisterType(tool);
        var bump = Inferring(tool);
        tool.MethodsList.Add(bump);
        _ = Keep(parent, slots.Int, Static);
        _ = slots.Closed(parent, bump.TypeParametersList[0]);
        slots.Refinements.Built.Model.GenericCalls.Record(bump, [view]);
        _ = slots.Closed(parent, view);

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.True(UnionSpecialization.Specializes(bump));
        Assert.Same(view, Assert.Single(Assert.Single(UnionSpecialization.InstancesOf(bump))));
    }

    [Theory]
    [InlineData("a copied class", "Probe.Base__Probe_Box_unknown_.Made", "Probe.Base__Probe_Box_unknown_.Made")]
    [InlineData("a class kept generic", "Probe.Base<dynamic>.Made", "Probe.Base<dynamic>.Made")]
    public void AnInheritedStaticIsNamedThroughTheCopyItsQualifiedNameReaches(string owner, string bare, string qualified)
    {
        var made = Keep(parent, slots.Int, Static);
        var derived = Derived(parent);
        if(owner == "a class kept generic")
        {
            Hold("an extension over it", derived);
        }

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        using var holding = FieldReceiver.Holding(derived, "Probe.HBase", []);

        Assert.Equal(bare, Emitted(new FieldReferenceExpression(HandBuiltModel.Node(), made)));
        Assert.Equal(qualified, Emitted(Read(new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(parent, view)), made)));
    }

    private static Field Keep(ConcreteType owner, IMistType type, MemberModifiers modifiers)
    {
        var field = new Field("Made", type, default, modifiers) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private static string Emitted(Expression expression)
    {
        var writer = new CSharpWriter();
        BodyEmitter.EmitExpression(expression, writer, new DiagnosticBag());
        return writer.ToString();
    }
}