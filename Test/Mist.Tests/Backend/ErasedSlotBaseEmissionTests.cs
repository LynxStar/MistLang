using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ErasedSlotBaseEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType box;
    private readonly TypeParameter item;

    public ErasedSlotBaseEmissionTests()
    {
        box = HandBuiltModel.Class("Box<>");
        box.Modifiers = DeclarationFragments.Public;
        item = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(item);
    }

    [Fact]
    public void AForwarderReadsTheTypeParameterAsObjectAndCastsWhatItIsHanded()
    {
        var get = Method("Get", item);
        var has = Method("Has", slots.Refinements.Bool, item);
        var me = Method("Me", slots.Closed(box, item));

        var lines = Emit(get, has, me);

        Assert.Contains("object ǀCall_Get();", lines);
        Assert.Contains("object Boxǀ1ǀAny.ǀCall_Get() => this.Get();", lines);
        Assert.Contains("bool Boxǀ1ǀAny.ǀCall_Has(object p0) => this.Has((T)p0);", lines);
        Assert.Contains("Probe.Boxǀ1ǀAny Boxǀ1ǀAny.ǀCall_Me() => this.Me();", lines);
    }

    [Fact]
    public void AResultHoldingAFunctionAnArrayOrAUnionOverTheTypeParameterIsAnsweredWholeAsTheObjectItself()
    {
        var made = Method("Fn", new FunctionType([], item));
        var listed = Method("Arr", slots.Closed(slots.Array, item, slots.Literal(2)));
        var either = Method("Either", new UnionType([item, slots.Refinements.String]));
        var paired = Method("Both", new TupleType([item, slots.Int]));
        var mixed = Method("Mixed", new TupleType([slots.Int, new TupleType([item, new FunctionType([], item)])]));

        var lines = Emit(made, listed, either, paired, mixed);

        Assert.Contains("dynamic Boxǀ1ǀAny.ǀCall_Fn() => this.Fn();", lines);
        Assert.Contains("dynamic Boxǀ1ǀAny.ǀCall_Arr() => this.Arr();", lines);
        Assert.Contains("dynamic Boxǀ1ǀAny.ǀCall_Either() => this.Either();", lines);
        Assert.Contains("(object, int) Boxǀ1ǀAny.ǀCall_Both() => this.Both();", lines);
        Assert.Contains("dynamic Boxǀ1ǀAny.ǀCall_Mixed() => this.Mixed();", lines);
    }

    [Fact]
    public void AMemberWhoseCallIsTrackedIsForwardedWithTheOverloadTheCallSiteNames()
    {
        var counted = HandBuiltModel.Struct("Counted");
        counted.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var fragments = new LifetimeFragments();
        counted.MethodsList.Add(new Method("Drop", fragments.Void, [], default) { DeclaringType = counted });
        var look = new Method("Look", slots.Int, [new Parameter("p0", item, default), new Parameter("p1", counted, default)], DeclarationFragments.Public)
        {
            DeclaringType = box,
            Body = HandBuiltModel.Block(),
        };
        box.MethodsList.Add(look);
        fragments.AddSourceTypes([counted, box]);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(fragments.Model.Model);

        var lines = Emit(look);

        Assert.True(ConstructionLowering.TracksCall(look));
        Assert.Contains("int ǀCall_Look(object p0, Probe.Counted p1);", lines);
        Assert.Contains("internal int ǀCall_Look(MistConstruction.Call ǀconstructionCall, object p0, Probe.Counted p1);", lines);
        Assert.Contains("int Boxǀ1ǀAny.ǀCall_Look(MistConstruction.Call ǀconstructionCall, object p0, Probe.Counted p1) => this.Look(ǀconstructionCall, (T)p0, p1);", lines);
    }

    private Method Method(string name, IMistType returned, params IMistType[] taken)
    {
        var parameters = taken.Select((type, i) => new Parameter($"p{i}", type, default)).ToList();
        var method = new Method(name, returned, parameters, DeclarationFragments.Public) { DeclaringType = box };
        box.MethodsList.Add(method);
        return method;
    }

    private List<string> Emit(params Method[] reached)
    {
        var forwarded = new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance) { [box] = [.. reached.Select(member => new Forwarded(member, null))] };
        using var bases = SlotBases.Enter([box], [], forwarded: forwarded);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var answered = false;
        SlotBaseEmitter.EmitDeclaration(box, "public ", writer, diagnostics);
        SlotBaseEmitter.EmitAnswers(box, writer, diagnostics, ref answered);
        Assert.False(diagnostics.HasErrors);
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}