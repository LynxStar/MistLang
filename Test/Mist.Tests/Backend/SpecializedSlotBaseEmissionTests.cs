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
public sealed class SpecializedSlotBaseEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType tag;
    private readonly ClassType holder;
    private readonly ClassType derived;
    private readonly Field own;

    public SpecializedSlotBaseEmissionTests()
    {
        tag = Class("Tag<>");
        holder = Class("Holder<>");
        derived = Class("Derived<>");
        _ = HandBuiltSlots.Generic(tag, "N", slots.Int);
        var held = new TypeParameter("T", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(held);
        _ = HandBuiltSlots.Generic(derived, "N", slots.Int);
        derived.BaseType = slots.Closed(holder, TagOrText(derived.TypeParametersList[0]));
        own = new Field("Own", slots.Int, OwnershipKind.Unrestricted, Public) { DeclaringType = derived };
        derived.FieldsList.Add(own);
        _ = slots.Closed(derived, slots.Literal(5));
        _ = slots.Closed(derived, slots.Literal(6));
        _ = slots.Closed(derived, UnknownType.Instance);
        _ = slots.Closed(derived, slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int));
    }

    [Fact]
    public void ASpecializedDeclarationsInstancesShareOneNominalBaseAndAClosingOfUnknownIsNoInstance()
    {
        var diagnostics = new DiagnosticBag();
        var model = slots.Refinements.Built.Model;
        var writer = new CSharpWriter();
        var anyEmitted = false;
        using var routes = SlotRoutes.Enter(Array.Empty<TypeParameter>());
        using var specialization = UnionSpecialization.Enter(model, diagnostics);
        using var bases = SlotBases.Enter([derived], [],
            forwarded: new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance) { [derived] = [new Forwarded(own, null)] });

        TypeEmitter.Emit(derived, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics, ref anyEmitted);

        var lines = writer.ToString().Split('\n').Select(line => line.Trim()).ToList();
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(["Derived__5", "Derived__6"], UnionSpecialization.InstancesOf(derived).Select(UnionSpecialization.Name));
        Assert.Equal(2, lines.Count(line => line.StartsWith("public class Derived__", StringComparison.Ordinal) && line.EndsWith(", Probe.Derived\u01C01\u01C0Any", StringComparison.Ordinal)));
        Assert.Equal(2, lines.Count(line => line == "ref int Probe.Derived\u01C01\u01C0Any.\u01C0Ref_Own => ref this.Own;"));
        _ = Assert.Single(lines, line => line == "public interface Derived\u01C01\u01C0Any");
        _ = Assert.Single(lines, line => line == "ref int \u01C0Ref_Own { get; }");
    }

    [Theory]
    [InlineData("union", true)]
    [InlineData("optional", true)]
    [InlineData("parameter", false)]
    public void TheBaseIsWrittenPerOrdinaryArgumentWhereAForwardedMemberHasNoSpellingOverAnOpenOne(string written, bool separate)
    {
        var built = slots.Refinements.Built;
        var wide = Class("Wide<,>");
        var ordinary = new TypeParameter("T", 0, wide.Scope, wide);
        wide.TypeParametersList.Add(ordinary);
        wide.TypeParametersList.Add(new TypeParameter("N", 1, wide.Scope, wide) { Domain = (MistType)slots.Int, IsDependent = true });
        var text = built.Type("String");
        var type = written switch
        {
            "union" => built.Interner.GetOrCreateUnionType([ordinary, text]),
            "optional" => built.Interner.GetOrCreateUnionType([ordinary, built.Type("Void")]),
            _ => ordinary,
        };
        _ = built.Interner.GetOrCreateUnionType([ordinary, text]);
        var slot = new Field("Slot", type, OwnershipKind.Unrestricted, Public) { DeclaringType = wide };
        wide.FieldsList.Add(slot);
        var number = new StructType("Int32", "Standard", null, null, null);
        _ = slots.Closed(wide, number, slots.Literal(5));
        _ = slots.Closed(wide, number, slots.Literal(6));
        var truth = built.Type("Boolean");
        var asked = slots.Closed(wide, truth, UnknownType.Instance);
        var forwarded = new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance) { [wide] = [new Forwarded(slot, null)] };
        using var routes = SlotRoutes.Enter(Array.Empty<TypeParameter>());
        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        var closings = SlotBases.Separate(built.Interner, forwarded);
        using var bases = SlotBases.Enter([wide], [], forwarded: forwarded, separate: closings);

        Assert.Equal(separate ? 2 : 0, SlotBases.Separate(wide).Count);
        Assert.Equal(separate ? "Probe.Wide\u01C02\u01C0Any__Standard_Boolean" : "Probe.Wide\u01C02\u01C0Any<bool>", SlotBases.Spelled(asked));
        Assert.Equal(written == "union", built.Interner.UnionTypes.Any(union => union.Constituents.Contains(truth) && union.Constituents.Contains(text)));
    }

    [Fact]
    public void AUnionHasNoCarrierWhereAConstituentIsSpelledDynamic()
    {
        var unknown = TagOrText(UnknownType.Instance);
        using var routes = SlotRoutes.Enter(Array.Empty<TypeParameter>());

        Assert.False(UnionCarrierEmitter.IsDeclarable(unknown));
        Assert.True(UnionCarrierEmitter.IsDeclarable(TagOrText(slots.Literal(5))));

        using var bases = SlotBases.Enter([tag], []);
        Assert.True(UnionCarrierEmitter.IsDeclarable(unknown));
    }

    private UnionType TagOrText(IMistType slot)
    {
        return (UnionType)slots.Refinements.Built.Interner.GetOrCreateUnionType([slots.Closed(tag, slot), slots.Refinements.Built.Type("String")]);
    }

    private ClassType Class(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = Public;
        _ = slots.Refinements.Built.Model.RegisterType(type);
        return type;
    }
}