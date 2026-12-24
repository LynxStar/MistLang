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
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class InheritedCarrierEmissionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Public)]
    [InlineData(Accessibility.Internal, Accessibility.Public)]
    [InlineData(Accessibility.Internal, Accessibility.Protected)]
    public void ACarrierOfAProtectedDotNetTypeIsDeclaredOnceAndTakesTheTypeFromEachClassThatNamesIt(Accessibility outer, Accessibility nested)
    {
        var (native, part) = DeclareNative();
        var (entry, other) = (Declare("Entry"), Declare("Other"));
        var inner = Declare("Inner", entry);
        var leaving = Declare("Leaving", nested == Accessibility.Protected ? entry : null);
        (entry.BaseType, inner.BaseType, leaving.BaseType, other.BaseType) = (native, native, inner, native);
        entry.Modifiers = Public with { Accessibility = outer };
        inner.Modifiers = Public with { Accessibility = nested };
        IMistType[] parts = [part, built.Type("String")];
        foreach(var type in new[] { entry, inner, leaving, other })
        {
            type.FieldsList.Add(new Field("Held", built.Interner.GetOrCreateUnionType(parts), OwnershipKind.Unrestricted, Public with { Accessibility = Accessibility.Protected }) { DeclaringType = type });
        }

        ClassType[] written = nested == Accessibility.Protected ? [entry, other] : [entry, leaving, other];
        var emitted = EmitCarriers([parts], [entry, inner, leaving, other], written);

        Assert.Contains("\npublic readonly struct Union_Part_String<\u01C0Confined0> where \u01C0Confined0 : class\n", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.Split("struct Union_Part_String").Length);
        Assert.Equal(5, emitted.Split("protected Union_Part_String<Probe.Native.Part> Held;").Length);
    }

    [Theory]
    [InlineData(Accessibility.Public, "public")]
    [InlineData(Accessibility.Internal, "internal")]
    public void ACarrierOfAProtectedDotNetTypeIsAsWideAsItsOtherPartsAllow(Accessibility other, string spelled)
    {
        var (native, part) = DeclareNative();
        var (entry, held) = (Declare("Entry"), Declare("Held"));
        entry.BaseType = native;
        held.Modifiers = Public with { Accessibility = other };

        var emitted = EmitCarriers([[part, held]], [entry], entry);

        Assert.Contains($"\n{spelled} readonly struct Union_Held_Part<\u01C0Confined0>", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Public, "protected")]
    [InlineData(Accessibility.Internal, "private protected")]
    public void AProtectedMemberIsNoWiderThanTheCarrierItNames(Accessibility other, string spelled)
    {
        var (entry, leaf, held) = (Declare("Entry"), Declare("Leaf"), Declare("Held"));
        var part = Declare("Part", entry);
        part.Modifiers = Public with { Accessibility = Accessibility.Protected };
        leaf.BaseType = entry;
        leaf.Modifiers = Public with { Accessibility = Accessibility.Internal };
        held.Modifiers = Public with { Accessibility = other };
        var union = built.Interner.GetOrCreateUnionType([part, held]);
        var level = Public with { Accessibility = Accessibility.Protected };
        leaf.FieldsList.Add(new Field("Kept", union, OwnershipKind.Unrestricted, level) { DeclaringType = leaf });
        leaf.PropertiesList.Add(new Property("Shown", union, level)
        {
            DeclaringType = leaf,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Private },
        });
        leaf.MethodsList.Add(new Method("Make", union, [new Parameter("taken", union)], level) { DeclaringType = leaf, Body = Returning(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("taken", union))) });
        leaf.ConstructorsList.Add(new Constructor("Leaf", leaf, [new Parameter("taken", union)], level) { DeclaringType = leaf, Body = HandBuiltModel.Block() });

        var emitted = EmitCarriers([[part, held]], [entry, leaf], leaf);

        Assert.Contains($"\n    {spelled} Entry.Union_Held_Part Kept;", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    {spelled} Entry.Union_Held_Part Shown {{ get; private set; }}", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    {spelled} Entry.Union_Held_Part Make(Entry.Union_Held_Part taken)", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    {spelled} Leaf(Entry.Union_Held_Part taken)", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ACarrierConfinedToTheAssemblyDeclaresTheConversionToAWiderOne()
    {
        var (native, part) = DeclareNative();
        var (entry, root, held) = (Declare("Entry"), Declare("Root"), Declare("Held"));
        (entry.BaseType, held.BaseType) = (native, root);
        held.Modifiers = Public with { Accessibility = Accessibility.Internal };

        var emitted = EmitCarriers([[part, held], [part, root]], [entry], entry);

        Assert.Contains("\ninternal readonly struct Union_Held_Part<", emitted, StringComparison.Ordinal);
        var narrow = emitted.IndexOf("struct Union_Held_Part", StringComparison.Ordinal);
        var wide = emitted.IndexOf("struct Union_Part_Root", StringComparison.Ordinal);
        var conversion = emitted.IndexOf("implicit operator Union_Part_Root<\u01C0Confined0>(Union_Held_Part<\u01C0Confined0> value)", StringComparison.Ordinal);
        Assert.InRange(conversion, narrow, wide);
        Assert.Equal(conversion, emitted.LastIndexOf("implicit operator Union_Part_Root<\u01C0Confined0>(Union_Held_Part<\u01C0Confined0> value)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Accessibility.Private)]
    [InlineData(Accessibility.Protected)]
    [InlineData(Accessibility.Public)]
    public void AClassNestedInAnotherHolderDeclaresNoCarrierOfItsOwn(Accessibility access)
    {
        var (native, part) = DeclareNative();
        var (outer, hidden, entry) = DeclareBesideHidden(native);
        var inner = Declare("Inner", entry);
        inner.BaseType = native;
        inner.Modifiers = Public with { Accessibility = access };

        var emitted = EmitCarriers([[part, hidden]], [entry, inner], outer);

        Assert.Equal(2, emitted.Split("struct Union_Hidden_Part").Length);
        Assert.Contains("\n        private readonly struct Union_Hidden_Part", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AClassOutsideDerivingFromANestedGenericDeclaresOneCarrierHoweverManyClosingsThatHas()
    {
        var (native, part) = DeclareNative();
        var (outer, hidden, entry) = DeclareBesideHidden(native);
        var (inner, leaving) = (Declare("Inner", entry), Declare("Leaving", outer));
        var parameter = new TypeParameter("T", 0, inner.Scope, inner);
        inner.TypeParametersList.Add(parameter);
        (inner.BaseType, leaving.BaseType) = (native, built.Interner.GetOrCreateConstructedType(inner, [built.Type("Int32")]));
        _ = built.Interner.GetOrCreateConstructedType(inner, [built.Type("Boolean")]);
        inner.FieldsList.Add(new Field("Own", built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]), OwnershipKind.Unrestricted, Public with { Accessibility = Accessibility.Private }) { DeclaringType = inner });

        var emitted = EmitCarriers([[part, hidden]], [entry, inner, leaving], leaving);

        Assert.Equal(2, emitted.Split("readonly struct Union_Hidden_Part").Length);
    }

    [Fact]
    public void AClassOutsideDerivingFromAClassThatDeclaresNoCarrierDeclaresItsOwn()
    {
        var (native, part) = DeclareNative();
        var (outer, hidden, entry) = DeclareBesideHidden(native);
        var (inner, leaving) = (Declare("Inner", entry), Declare("Leaving", outer));
        (inner.BaseType, leaving.BaseType) = (native, inner);

        var emitted = EmitCarriers([[part, hidden]], [entry, inner, leaving], leaving);

        Assert.Contains("\n    private readonly struct Union_Hidden_Part", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "\n        private readonly struct Union_Hidden_Part\n")]
    [InlineData(true, "\ninternal readonly struct Union_Hidden_Part<\u01C0Confined0>")]
    public void ACarrierThatNamesAPrivateTypeReachesADerivedClassThatNamesIt(bool named, string spelled)
    {
        var (native, part) = DeclareNative();
        var (outer, hidden, entry) = DeclareBesideHidden(native);
        var leaf = Declare("Leaf", outer);
        leaf.BaseType = entry;
        if(named)
        {
            leaf.FieldsList.Add(new Field("Held", built.Interner.GetOrCreateUnionType([part, hidden]), OwnershipKind.Unrestricted, Public with { Accessibility = Accessibility.Private }) { DeclaringType = leaf });
        }

        var emitted = EmitCarriers([[part, hidden]], [entry, leaf], outer);

        Assert.Contains(spelled, emitted, StringComparison.Ordinal);
        Assert.Contains($"{(named ? "internal" : "private")} class Hidden", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("the holder", "private readonly struct", "private class Hidden")]
    [InlineData("a derived class", "private protected readonly struct", "internal class Hidden")]
    public void ACarrierOfAProtectedTypeAndAPrivateOneAroundItsHolderReachesADerivedClassThatNamesIt(string naming, string spelled, string hiddenPart)
    {
        var outer = Declare("Outer");
        var (hidden, root, leaf) = (Declare("Hidden", outer), Declare("Root", outer), Declare("Leaf", outer));
        var part = Declare("Part", root);
        hidden.Modifiers = Public with { Accessibility = Accessibility.Private };
        part.Modifiers = Public with { Accessibility = Accessibility.Protected };
        leaf.BaseType = root;
        AddToSelf(outer);
        var holder = naming == "the holder" ? root : leaf;
        holder.FieldsList.Add(new Field("Held", built.Interner.GetOrCreateUnionType([part, hidden]), OwnershipKind.Unrestricted, Public with { Accessibility = Accessibility.Private }) { DeclaringType = holder });

        var emitted = EmitCarriers([[part, hidden]], [], outer);

        Assert.Contains($"\n        {spelled} Union_Hidden_Part", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    {hiddenPart}", emitted, StringComparison.Ordinal);
    }

    /// <summary>
    /// C# refuses a member typed by a struct less visible than itself, so the struct a derived class exposes is internal and the
    /// protected type in it reaches as far.
    /// </summary>
    [Theory]
    [InlineData(Accessibility.Private, "private protected readonly struct", "protected class Part")]
    [InlineData(Accessibility.Protected, "internal readonly struct", "protected internal class Part")]
    public void ACarrierOfAProtectedAndAnInternalTypeReachesTheClassesThatDeriveFromItsHolder(Accessibility field, string spelled, string protectedPart)
    {
        var (root, low, wide) = (Declare("Root"), Declare("Low"), Declare("Wide"));
        var part = Declare("Part", root);
        part.Modifiers = Public with { Accessibility = Accessibility.Protected };
        low.Modifiers = wide.Modifiers = Public with { Accessibility = Accessibility.Internal };
        low.BaseType = root;
        AddToSelf(root, low, wide);
        low.FieldsList.Add(new Field("Held", built.Interner.GetOrCreateUnionType([part, wide]), OwnershipKind.Unrestricted, Public with { Accessibility = field }) { DeclaringType = low });

        var emitted = EmitCarriers([[part, wide]], [], root);

        Assert.Contains($"\n    {spelled} Union_Part_Wide", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    {protectedPart}", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AUnionOfProtectedTypesThatNoClassAroundThemInheritsIsHeldWhereItsPartsAreGranted()
    {
        var (one, two) = (Declare("One"), Declare("Two"));
        var (first, second) = (Declare("First", one), Declare("Second", two));
        first.Modifiers = second.Modifiers = Public with { Accessibility = Accessibility.Protected };
        AddToSelf(one, two);
        _ = built.Interner.GetOrCreateUnionType([first, second]);

        var emitted = EmitCarriers([[first, second]], [], one, two);

        Assert.Contains("internal readonly struct Union_First_Second", emitted, StringComparison.Ordinal);
        Assert.Contains("protected internal class First", emitted, StringComparison.Ordinal);
        Assert.Contains("protected internal class Second", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ACarrierThatAlsoNamesAPrivateTypeIsDeclaredOnlyWhereBothAreInReach()
    {
        var (native, part) = DeclareNative();
        var outer = Declare("Outer");
        var (hidden, entry, other) = (Declare("Hidden", outer), Declare("Entry", outer), Declare("Other"));
        hidden.Modifiers = Public with { Accessibility = Accessibility.Private };
        (entry.BaseType, other.BaseType) = (native, native);

        var emitted = EmitCarriers([[part, hidden]], [entry, other], outer, other);

        Assert.Contains("\n        private readonly struct Union_Hidden_Part", emitted, StringComparison.Ordinal);
        Assert.Equal(emitted.IndexOf("struct Union_Hidden_Part", StringComparison.Ordinal), emitted.LastIndexOf("struct Union_Hidden_Part", StringComparison.Ordinal));
    }

    private void AddToSelf(params ClassType[] types)
    {
        var unit = new CompilationUnit { SourcePath = "probe.mist" };
        unit.Types.AddRange(types);
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
    }

    private (ClassType Native, ClassType Part) DeclareNative()
    {
        var native = Declare("Native");
        var part = Declare("Part", native);
        part.Modifiers = Public with { Accessibility = Accessibility.Protected };
        native.Assembly = part.Assembly = new MistAssembly("Framework", MistAssemblyKind.Ambient);
        return (native, part);
    }

    private (ClassType Outer, ClassType Hidden, ClassType Entry) DeclareBesideHidden(ClassType native)
    {
        var outer = Declare("Outer");
        var (hidden, entry) = (Declare("Hidden", outer), Declare("Entry", outer));
        hidden.Modifiers = Public with { Accessibility = Accessibility.Private };
        entry.BaseType = native;
        AddToSelf(outer);
        return (outer, hidden, entry);
    }

    private string EmitCarriers(IEnumerable<IMistType[]> unions, ClassType[] entries, params ClassType[] emitted)
    {
        var held = unions.Select(parts => Assert.IsType<UnionType>(built.Interner.GetOrCreateUnionType(parts))).ToList();
        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        using var names = UnionCarrierNames.Disambiguating(held);
        using var carriers = UnionCarriers.Enter(held, entries);
        var global = new CSharpWriter();
        UnionCarriers.EmitGlobal(global);
        return string.Concat(emitted.Select(type => Emit(type, diagnostics)).Prepend(global.ToString())).ReplaceLineEndings("\n");
    }

    private ClassType Declare(string name, ClassType? declaring = null)
    {
        var type = new ClassType(name, "Probe", new Scope(declaring?.Scope), declaring, null) { Modifiers = Public };
        declaring?.NestedTypes.Add(type);
        _ = built.Model.RegisterType(type);
        return type;
    }

    private static string Emit(ClassType type, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        var anyEmitted = false;
        TypeEmitter.Emit(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}