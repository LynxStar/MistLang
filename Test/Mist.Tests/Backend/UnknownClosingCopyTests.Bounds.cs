using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class UnknownClosingCopyTests
{
    [Theory]
    [InlineData("view", true, true)]
    [InlineData("view", false, false)]
    [InlineData("known", true, false)]
    [InlineData("unknown", true, false)]
    public void AMethodClosedWithAViewWhereItsParameterIsBoundedIsCopiedWithTheClassAndTheBoundOfTheView(string element, bool bounded, bool copied)
    {
        var built = slots.Refinements.Built;
        Sighted("method", hasBody: true);
        var via = Bounded(element == "unknown" ? slots.Int : slots.Closed(parent, Named(element)), Named(element), bounded);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(copied, UnionSpecialization.Specializes(via));
        Assert.Equal(copied, UnionSpecialization.Specializes(parent));
        Assert.Equal(copied, UnionSpecialization.Specializes(sight));
    }

    [Theory]
    [InlineData("view", false, true)]
    [InlineData("view", true, true)]
    [InlineData("unknown", true, false)]
    [InlineData("known", true, false)]
    public void AClassDerivingFromAViewClosedBaseMeetsTheBoundOfACopiedMethod(string element, bool hasBody, bool copied)
    {
        Sighted("parameter", hasBody);
        var derived = HandBuiltModel.Class("H", slots.Closed(parent, Named(element)));
        _ = slots.Refinements.Built.Model.RegisterType(derived);
        var via = Bounded(derived, Named(element));

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(copied, UnionSpecialization.Specializes(via));
        Assert.Equal(copied, UnionSpecialization.Specializes(sight));
    }

    [Theory]
    [InlineData("view", true)]
    [InlineData("unknown", false)]
    public void ABoundOverAConstructionOfTheParameterAsksForACopyOnlyWhereTheParameterHoldsAView(string element, bool copied)
    {
        Sighted("parameter", hasBody: false);
        var conformer = HandBuiltModel.Class("H");
        conformer.BaseAbstractTypes.Add(slots.Closed(sight, slots.Closed(box, Named(element))));
        _ = slots.Refinements.Built.Model.RegisterType(conformer);
        var via = Bounded(conformer, Named(element), constructed: true);

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(copied, UnionSpecialization.Specializes(via));
        Assert.Equal(copied, UnionSpecialization.Specializes(sight));
    }

    [Theory]
    [InlineData("view", "known", true)]
    [InlineData("view", "unknown", false)]
    [InlineData("tuple", "known", true)]
    [InlineData("tuple", "unknown", false)]
    [InlineData("array", "known", true)]
    [InlineData("array", "unknown", false)]
    public void AClassThatAlsoImplementsTheBoundAsCSharpSpellsItAsksForNoCopy(string shape, string also, bool copied)
    {
        Sighted("parameter", hasBody: false);
        var conformer = HandBuiltModel.Class("H");
        conformer.BaseAbstractTypes.AddRange([slots.Closed(sight, shaped(Named("view"))), slots.Closed(sight, shaped(also == "unknown" ? UnknownType.Instance : slots.Int))]);
        _ = slots.Refinements.Built.Model.RegisterType(conformer);
        var via = Bounded(conformer, shaped(Named("view")));

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(copied, UnionSpecialization.Specializes(via));

        IMistType shaped(IMistType element)
        {
            return shape switch
            {
                "tuple" => new TupleType([element, slots.Int]),
                "array" => slots.Closed(slots.Array, element, slots.Literal(1)),
                _ => element,
            };
        }
    }

    [Theory]
    [InlineData("parameter", true)]
    [InlineData("method", false)]
    public void ABoundWhoseCopiesHaveNoEndStaysOneInterfaceWhereEachDefaultItLosesHasACompanion(string slot, bool kept)
    {
        Sighted(slot, hasBody: true);
        _ = slots.Closed(sight, slots.Closed(box, sight.TypeParametersList[0]));
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = Bounded(slots.Closed(parent, Named("view")), Named("view"));
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, diagnostics);

        Assert.Equal(kept ? [] : [BackendDiagnostics.UnboundedSpecialization.Number], diagnostics.Admitted.Select(reported => reported.Number));
        Assert.Equal(!kept, UnionSpecialization.Specializes(sight));
        Assert.Equal(kept, ViewSlots.Has(sight.MethodsList[0]));
    }

    [Fact]
    public void ACompanionTakesAnyObjectAndIsNamedOnlyWhereAViewIsHanded()
    {
        Sighted("parameter", hasBody: true);
        _ = slots.Closed(sight, slots.Closed(box, sight.TypeParametersList[0]));
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        var closed = slots.Closed(parent, Named("view"));
        var (slot, promised, answer) = (sight.MethodsList[0], new CSharpWriter(), new CSharpWriter());
        var any = false;

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        ViewSlots.EmitContract(slot, promised);
        using(TypeEmitter.Specializing(closed))
        {
            ConstraintSlotBridgeEmitter.Emit(parent, answer, new DiagnosticBag(), ref any);
        }

        var name = ViewSlots.CallName(slot, slots.Closed(sight, Named("view")));
        Assert.Equal($"int {name}(object? x) => Take((T)x!);", promised.ToString().Trim());
        Assert.Contains($"int Probe.ISight<Probe.Box<object>>.{name}(object? x) => this.Take(x);", answer.ToString(), StringComparison.Ordinal);
        Assert.Null(ViewSlots.CallName(slot, slots.Closed(sight, Named("known"))));
        Assert.Null(ViewSlots.CallName(slot, closed));
    }

    [Theory]
    [InlineData(false, "int Probe.ISight<Probe.Box<object>>.Item(Probe.Box<object> x, (int a, int b) z) => this.Item((object)x, z);")]
    [InlineData(true, "int Probe.{0}.Item(dynamic x, (int a, int b) z) => this.Item((object)x, z);")]
    public void AForwarderIsWrittenInTheClosingOfACopiedAbstract(bool copied, string expected)
    {
        Sighted("parameter", hasBody: !copied);
        foreach(var (type, names) in new (MemberType, string[])[] { (sight, ["a", "b"]), (parent, ["x", "y"]) })
        {
            type.MethodsList.Add(new Method("Item", slots.Int, [new Parameter("x", type.TypeParametersList[0]), new Parameter("z", new NamedTupleType(new TupleType([slots.Int, slots.Int]), [.. names]))],
                new MemberModifiers { Accessibility = Accessibility.Public })
            { DeclaringType = type });
        }

        if(!copied)
        {
            _ = slots.Closed(sight, slots.Closed(box, sight.TypeParametersList[0]));
        }

        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        var (closed, writer, any) = (slots.Closed(parent, Named("view")), new CSharpWriter(), false);

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        using(TypeEmitter.Specializing(closed))
        {
            ConstraintSlotBridgeEmitter.Emit(parent, writer, new DiagnosticBag(), ref any);
        }

        var name = UnionSpecialization.InstancesOf(sight).Select(UnionSpecialization.Name).SingleOrDefault() ?? "";
        Assert.Contains(expected.Replace("{0}", name, StringComparison.Ordinal), writer.ToString().Split('\n').Select(line => line.Trim()));
    }

    private void Sighted(string slot, bool hasBody)
    {
        _ = slots.Refinements.Built.Model.RegisterType(sight);
        parent.BaseAbstractTypes.Add(slots.Closed(sight, parent.TypeParametersList[0]));
        Answers(slot);
        var promised = sight.MethodsList[0];
        sight.MethodsList[0] = new Method(promised.Name, promised.ReturnType, promised.ParametersList, promised.Modifiers) { DeclaringType = sight, Body = hasBody ? HandBuiltModel.Block() : null };
    }

    private Method Bounded(IMistType item, IMistType element, bool bounded = true, bool constructed = false)
    {
        var host = HandBuiltModel.Class("Host");
        var via = new Method("Via", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = host, DeclarationNode = HandBuiltModel.Node() };
        var (held, closing) = (new TypeParameter("S", 0, host.Scope, null) { DeclaringMethod = via }, new TypeParameter("T", 1, host.Scope, null) { DeclaringMethod = via });
        held.ConstraintsList.AddRange(bounded ? [new TypeConstraint(slots.Closed(sight, constructed ? slots.Closed(box, closing) : closing))] : []);
        via.TypeParametersList.AddRange([held, closing]);
        host.MethodsList.Add(via);
        _ = slots.Refinements.Built.Model.RegisterType(host);
        slots.Refinements.Built.Model.GenericCalls.Record(via, [item, element]);
        return via;
    }
}