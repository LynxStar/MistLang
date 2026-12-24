using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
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
    [InlineData("view", "unknown", true)]
    [InlineData("view", "answered alike", false)]
    [InlineData("tuple", "known", true)]
    [InlineData("tuple", "unknown", true)]
    [InlineData("tuple", "answered alike", false)]
    [InlineData("array", "known", true)]
    [InlineData("array", "unknown", false)]
    [InlineData("array", "answered alike", false)]
    [InlineData("argument", "known", true)]
    [InlineData("argument", "unknown", true)]
    [InlineData("argument", "answered alike", false)]
    [InlineData("result", "known", true)]
    [InlineData("result", "unknown", true)]
    [InlineData("result", "answered alike", false)]
    public void AClassThatAlsoImplementsTheBoundAsCSharpSpellsItAsksForACopyWhereItAnswersApart(string shape, string also, bool copied)
    {
        Sighted("parameter", hasBody: false);
        var conformer = Conformer(also != "answered alike", Shaped(shape, Named("view")), Shaped(shape, also == "known" ? slots.Int : UnknownType.Instance));
        var via = Bounded(conformer, Shaped(shape, Named("view")));

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(copied, UnionSpecialization.Specializes(via));
    }

    [Theory]
    [InlineData("known", true)]
    [InlineData("unknown", false)]
    public void ACopyCSharpDoesNotNeedIsNotMadeBesideOneWithoutAnEnd(string also, bool copied)
    {
        Sighted("parameter", hasBody: false);
        var conformer = Conformer(answers: true, Named("view"), also == "known" ? slots.Int : UnknownType.Instance);
        var via = Bounded(conformer, Named("view"));
        var growing = Bounded(conformer, Named("view"), host: "Growing", grows: true);
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, diagnostics);

        Assert.Equal(copied, UnionSpecialization.Specializes(via));
        Assert.Equal(copied, UnionSpecialization.Specializes(growing));
        Assert.Equal(copied ? [BackendDiagnostics.UnboundedSpecialization.Number] : [], diagnostics.Admitted.Select(reported => reported.Number));
    }

    [Theory]
    [InlineData("known", true)]
    [InlineData("relevant", false)]
    [InlineData("absent", false)]
    [InlineData("generic class", false)]
    public void ACopyCSharpDoesNotNeedIsMadeOnlyWhereEveryOtherClosingKeepsItsMeaning(string other, bool copied)
    {
        Sighted("parameter", hasBody: false);
        var via = Bounded(Conformer(answers: true, Named("view"), UnknownType.Instance), Named("view"));
        var (held, closing) = (HandBuiltRefinements.Local(via.TypeParametersList[0], "s"), HandBuiltRefinements.Local(via.TypeParametersList[1], "t"));
        var slot = sight.MethodsList[0];
        via.Body!.Statements = [HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), held, slot.Name, slots.Int, member: new MethodGroupResult([slot])), [closing], slots.Int, slot, [via.TypeParametersList[1]]))];
        var relevant = HandBuiltModel.Class("Resource");
        relevant.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var element = other switch
        {
            "relevant" => relevant,
            "absent" => slots.Refinements.Built.Interner.GetOrCreateUnionType([slots.Int, slots.Refinements.Built.Type("Void")]),
            _ => slots.Int,
        };
        var plain = HandBuiltModel.Class("Plain");
        plain.BaseAbstractTypes.Add(slots.Closed(sight, element));
        plain.MethodsList.Add(new Method("Take", slots.Int, [new Parameter("x", element)], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = plain });
        _ = slots.Refinements.Built.Model.RegisterType(plain);
        slots.Refinements.Built.Model.GenericCalls.Record(via, [other == "generic class" ? slots.Closed(parent, element) : plain, element]);
        slots.Refinements.Built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit { SourcePath = "hand-built.mist", Types = { via.DeclaringType! } });

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(copied, UnionSpecialization.Specializes(via));
    }

    [Theory]
    [InlineData("view", true)]
    [InlineData("known", false)]
    public void ATypeACopiedMethodCreatesIsCopiedWhereItsParameterIsBoundedByAViewClosing(string element, bool copied)
    {
        Sighted("parameter", hasBody: false);
        sight.MethodsList.Clear();
        var holder = Generic("Holder<>");
        var held = new TypeParameter("S", 1, holder.Scope, holder);
        held.ConstraintsList.Add(new TypeConstraint(slots.Closed(sight, holder.TypeParametersList[0])));
        holder.TypeParametersList.Add(held);
        var via = Bounded(Conformer(answers: false, Named(element)), Named(element));
        var created = slots.Closed(holder, via.TypeParametersList[1], via.TypeParametersList[0]);
        via.Body!.Statements = [HandBuiltRefinements.Evaluate(new NewExpression(HandBuiltModel.Node(), created, [], null, [], null))];
        slots.Refinements.Built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit { SourcePath = "hand-built.mist", Types = { via.DeclaringType! } });

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(copied, UnionSpecialization.Specializes(holder));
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

    private ClassType Conformer(bool answers, params ReadOnlySpan<IMistType> closings)
    {
        var conformer = HandBuiltModel.Class("H");
        foreach(var closing in closings)
        {
            conformer.BaseAbstractTypes.Add(slots.Closed(sight, closing));
            conformer.MethodsList.AddRange(answers ? [new Method("Take", slots.Int, [new Parameter("x", closing)], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = conformer }] : []);
        }

        _ = slots.Refinements.Built.Model.RegisterType(conformer);
        return conformer;
    }

    private IMistType Shaped(string shape, IMistType element)
    {
        return shape switch
        {
            "tuple" => new TupleType([element, slots.Int]),
            "array" => slots.Closed(slots.Array, element, slots.Literal(1)),
            "argument" => new FunctionType([element], slots.Int),
            "result" => new FunctionType([slots.Int], element),
            _ => element,
        };
    }

    private Method Bounded(IMistType item, IMistType element, bool bounded = true, bool constructed = false, string host = "Host", bool grows = false)
    {
        var declaring = HandBuiltModel.Class(host);
        var via = new Method("Via", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = declaring, DeclarationNode = HandBuiltModel.Node(), Body = HandBuiltModel.Block() };
        var (held, closing) = (new TypeParameter("S", 0, declaring.Scope, null) { DeclaringMethod = via }, new TypeParameter("T", 1, declaring.Scope, null) { DeclaringMethod = via });
        held.ConstraintsList.AddRange(bounded ? [new TypeConstraint(slots.Closed(sight, constructed ? slots.Closed(box, closing) : closing))] : []);
        via.TypeParametersList.AddRange([held, closing]);
        declaring.MethodsList.Add(via);
        _ = slots.Refinements.Built.Model.RegisterType(declaring);
        if(grows)
        {
            var step = new TypeParameter("U", 2, declaring.Scope, null) { DeclaringMethod = via };
            via.TypeParametersList.Add(step);
            slots.Refinements.Built.Model.GenericCalls.Record(via, [held, closing, slots.Closed(box, step)]);
        }

        slots.Refinements.Built.Model.GenericCalls.Record(via, [item, element, .. grows ? [slots.Int] : Array.Empty<IMistType>()]);
        return via;
    }
}