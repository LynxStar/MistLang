using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// abstract ISource { type Item; }   class Cursor<T> where T : ISource, over conformers that fill Item with a Cursor.
[Trait("Tier", "2")]
public sealed class CyclicSlotFillerTests
{
    private static readonly MistAssembly Assembly = new("Probe", MistAssemblyKind.Self);

    private readonly HandBuiltModel built = new();
    private readonly AbstractType source = new("ISource", "Probe", new Scope(null), null, null) { Assembly = Assembly };
    private readonly ClassType cursor;

    public CyclicSlotFillerTests()
    {
        source.TypeSlotsList.Add(new TypeSlot("Item", 0, source.Scope, source));
        cursor = Declared("Cursor<>");
        Parameter(cursor).ConstraintsList.Add(new TypeConstraint(source));
    }

    [Fact]
    public void AConstructionThatFillsASlotOfItsOwnArgumentIsNamedForItsClosing()
    {
        var bag = Declared("Bag");
        var closing = Over(bag);
        Fill(bag, closing);

        using var specialization = Enter();

        Assert.Equal("Probe.Cursor__Probe_Bag", TypeNameEmitter.Emit(closing));
    }

    [Fact]
    public void ConformersThatFillTheirSlotsWithConstructionsOverEachOtherAreNamedForTheirClosings()
    {
        var first = Declared("First");
        var second = Declared("Second");
        Fill(first, Over(second));
        Fill(second, Over(first));

        using var specialization = Enter();

        Assert.Equal("Probe.Cursor__Probe_First", TypeNameEmitter.Emit(Over(first)));
        Assert.Equal("Probe.Cursor__Probe_Second", TypeNameEmitter.Emit(Over(second)));
    }

    [Fact]
    public void AGenericConformerIsEmittedForEachClosingWithTheTypeItsSlotNames()
    {
        var bag = Declared("Bag<>");
        var open = Over(built.Interner.GetOrCreateConstructedType(bag, [Parameter(bag)]));
        Fill(bag, open);
        var closing = Over(built.Interner.GetOrCreateConstructedType(bag, [built.Type("Int32")]));

        using var specialization = Enter();

        Assert.True(UnionSpecialization.Specializes(bag));
        Assert.StartsWith("Probe.Cursor__Probe_Bag", TypeNameEmitter.Emit(closing), StringComparison.Ordinal);
        Assert.Equal("Probe.Cursor<Probe.Bag<X>>", TypeNameEmitter.Emit(open));
    }

    [Fact]
    public void AFillerThatEndsLeavesTheTypeGeneric()
    {
        var words = Declared("Words");
        Fill(words, built.Type("String"));
        var nested = Declared("Nested");
        Fill(nested, Over(words));

        using var specialization = Enter();

        Assert.False(UnionSpecialization.Specializes(cursor));
        Assert.Equal("Probe.Cursor<Probe.Nested, Probe.Cursor<Probe.Words, string>>", TypeNameEmitter.Emit(Over(nested)));
    }

    private static ClassType Declared(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()) { Assembly = Assembly, Modifiers = DeclarationFragments.Public };
    }

    private static TypeParameter Parameter(ClassType owner)
    {
        if(owner.TypeParametersList.Count == 0)
        {
            owner.TypeParametersList.Add(new TypeParameter("X", 0, owner.Scope, owner));
        }

        return owner.TypeParametersList[0];
    }

    private ConstructedType Over(IMistType argument)
    {
        return built.Interner.GetOrCreateConstructedType(cursor, [argument]);
    }

    private void Fill(ClassType conformer, IMistType filler)
    {
        conformer.BaseAbstractTypes.Add(source);
        conformer.NestedTypes.Add(new TypeAlias("Item", "Probe", conformer.Scope, conformer, null!) { AliasedType = filler });
        _ = built.Model.RegisterType(conformer);
    }

    private IDisposable Enter()
    {
        _ = built.Model.RegisterType(cursor);
        var diagnostics = new DiagnosticBag();
        var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return specialization;
    }
}