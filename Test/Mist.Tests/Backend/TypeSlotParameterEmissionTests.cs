using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// abstract ISource { type Item : new(); }   class Words : ISource { type Item = string; }   class Maker<T> where T : ISource
[Trait("Tier", "2")]
public sealed class TypeSlotParameterEmissionTests
{
    private const string Item = "__associated_type0_0_0";

    private static readonly MistAssembly Assembly = new("Probe", MistAssemblyKind.Self);

    private readonly HandBuiltModel built = new();
    private readonly AbstractType source = new("ISource", "Probe", new Scope(null), null, null) { Assembly = Assembly };
    private readonly ClassType words = Declared("Words");

    public TypeSlotParameterEmissionTests()
    {
        var item = new TypeSlot("Item", 0, source.Scope, source);
        item.ConstraintsList.Add(new ConstructorConstraint([]));
        source.TypeSlotsList.Add(item);
        words.BaseAbstractTypes.Add(source);
        words.NestedTypes.Add(new TypeAlias("Item", "Probe", words.Scope, words, null!) { AliasedType = built.Type("String") });
    }

    [Fact]
    public void AGenericTypeDeclaresAParameterForEachSlotItsOwnParametersReach()
    {
        var maker = Declared("Maker<>");
        var item = Associated(Constrained(maker));
        _ = DeclarationFragments.Method(maker, "Make", item);

        var lines = Emit(maker);

        Assert.Contains($"public class Maker<T, {Item}>", lines);
        Assert.Contains($"where T : Probe.ISource<{Item}>", lines);
        Assert.Contains($"where {Item} : new()", lines);
        Assert.Contains(lines, line => line.StartsWith($"public {Item} Make()", StringComparison.Ordinal));
    }

    [Fact]
    public void AConstructionPassesWhatItsArgumentFillsTheSlotWith()
    {
        var maker = Declared("Maker<>");
        _ = Constrained(maker);
        var other = Declared("Other<>");
        var parameter = Constrained(other);
        var free = Declared("Free<>");
        free.TypeParametersList.Add(new TypeParameter("T", 0, free.Scope, free));

        Assert.Equal("Probe.Maker<Probe.Words, string>", TypeNameEmitter.Emit(built.Interner.GetOrCreateConstructedType(maker, [words])));
        Assert.Equal($"Probe.Maker<T, {Item}>", TypeNameEmitter.Emit(built.Interner.GetOrCreateConstructedType(maker, [parameter])));
        Assert.Equal("Probe.Free<Probe.Words>", TypeNameEmitter.Emit(built.Interner.GetOrCreateConstructedType(free, [words])));
    }

    [Fact]
    public void ATypeItsNestedTypeAndAMethodNameTheirParametersApart()
    {
        var outer = Declared("Outer<>");
        var inner = new ClassType("Inner<>", "Probe", outer.Scope, outer, null) { Assembly = Assembly, Modifiers = DeclarationFragments.Public };
        var method = DeclarationFragments.Method(inner, "Read", built.Type("String"));
        var own = new TypeParameter("T", 0, inner.Scope, inner) { DeclaringMethod = method };
        own.ConstraintsList.Add(new TypeConstraint(source));

        var names = new[] { Constrained(outer), Constrained(inner), own }.Select(parameter => SlotLift.Name(Associated(parameter)));

        Assert.Equal([Item, "__associated_type1_0_0", "__associated_0_0"], names);
    }

    [Fact]
    public void AnOptionalOfAnUnconstrainedSlotIsEmittedForEachClosing()
    {
        source.TypeSlotsList[0].ConstraintsList.Clear();
        var maker = Declared("Maker<>");
        var item = Associated(Constrained(maker));
        var optional = built.Interner.GetOrCreateUnionType([item, built.Type("Void")]);
        _ = DeclarationFragments.Method(maker, "Find", optional);
        var closing = built.Interner.GetOrCreateConstructedType(maker, [words]);
        _ = built.Model.RegisterType(maker);
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.True(UnionSpecialization.Specializes(maker));
        Assert.Equal("Probe.Maker__Probe_Words", TypeNameEmitter.Emit(closing));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ACopyReachesTheFieldsOfAConstructionThroughAHolderWithTheSameParameters()
    {
        var maker = Declared("Maker<>");
        var item = Associated(Constrained(maker));
        maker.FieldsList.Add(new Field("kept", item, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = maker });
        var clone = Declared("Copy");
        clone.CloneSource = maker;
        clone.CloneSourceType = built.Interner.GetOrCreateConstructedType(maker, [words]);
        var writer = new CSharpWriter();

        CloneCopyEmitter.EmitAccessors(clone, writer, new DiagnosticBag());

        Assert.Contains($"_Access<T, {Item}>", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains($"where T : Probe.ISource<{Item}>", writer.ToString(), StringComparison.Ordinal);
    }

    private static ClassType Declared(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()) { Assembly = Assembly, Modifiers = DeclarationFragments.Public };
    }

    private TypeParameter Constrained(ClassType owner)
    {
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        parameter.ConstraintsList.Add(new TypeConstraint(source));
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }

    private AssociatedType Associated(TypeParameter receiver)
    {
        return built.Interner.GetOrCreateAssociatedType(receiver, source.TypeSlotsList[0], source, []);
    }

    private List<string> Emit(ClassType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}