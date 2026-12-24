using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A <c>new(Key)</c> constraint is met by a public top-level interface, so where <c>Key</c> is not public the
/// parameter is built through a factory (generic-constraints Requirement 8.4).
/// </summary>
public sealed class ConfinedConstructorConstraintTests
{
    private readonly DeclarationFragments source = new();
    private readonly MistAssembly self;
    private readonly ClassType host;

    public ConfinedConstructorConstraintTests()
    {
        self = source.Built.Model.AddSelfAssembly("probe");
        host = Register(source.Class("Host"));
        var unit = new CompilationUnit { SourcePath = "host.mist" };
        unit.Types.Add(host);
        ConstructorConstraintInterfaces.Reset();
        self.CompilationUnits.Add(unit);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Public, false)]
    [InlineData(Accessibility.Internal, true)]
    [InlineData(Accessibility.Protected, true)]
    [InlineData(Accessibility.Private, true)]
    public void AConstraintIsConfinedByAClosedPositionThatIsNotPublic(Accessibility access, bool confined)
    {
        var key = Register(source.Class("Key", host, access));
        var parameter = Constrain(Register(source.Class("Maker<>", host)), key);
        var open = new ConstructedType(source.Class("Pair<,>", host), [key, parameter]);

        Assert.Equal(confined, ConstructorConstraintInterfaces.IsConfined(parameter));
        Assert.False(ConstructorConstraintInterfaces.IsConfined([source.Built.Type("Int32"), open]));
        Assert.Equal(confined, ClosingWitnesses.Factored([], [], new HashSet<TypeParameter>(), confined ? [parameter] : []).Contains(parameter));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Public, false)]
    [InlineData(Accessibility.Private, true)]
    public void AConstraintIsConfinedByATypeNestedInAGenericThatIsNotPublic(Accessibility access, bool confined)
    {
        var outer = Register(source.Class("Outer<>", host));
        outer.TypeParametersList.Add(new TypeParameter("K", 0, outer.Scope, outer));

        Assert.Equal(confined, ConstructorConstraintInterfaces.IsConfined([source.Class("Node", outer, access)]));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Public, "public class Lock : Mist.Emission.CSharp.__IConstruct_Refusal_dHost_dKey<Lock>")]
    [InlineData(Accessibility.Internal, "public class Lock")]
    [InlineData(Accessibility.Private, "public class Lock")]
    public void ATypeClosingAConfinedConstraintImplementsNoInterface(Accessibility access, string declared)
    {
        var key = Register(source.Class("Key", host, access));
        var maker = Register(source.Class("Maker<>", host));
        _ = Constrain(maker, key);
        var made = Register(source.Class("Lock", host));
        made.ConstructorsList.Add(new Constructor("Lock", made, [new Parameter("k", key)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = made,
            Body = HandBuiltModel.Block(),
        });
        source.Built.Model.ConstructorConstraintClosures.RecordType(maker, [made], HandBuiltModel.Node());

        var lines = Emit(made);
        var makerLines = Emit(maker);

        Assert.Contains(declared, lines);
        Assert.Contains("private readonly System.Func<Refusal.Host.Key, T> __construct_T_0;", makerLines);
        Assert.Equal(access == Accessibility.Public, makerLines.Exists(line => line.StartsWith("where T : Mist.Emission.CSharp.__IConstruct_", StringComparison.Ordinal)));
        Assert.Equal(access == Accessibility.Public, ConstructorConstraintInterfaces.Used());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Public, false)]
    [InlineData(Accessibility.Private, true)]
    public void AnAbstractReadsAConfinedFactoryFromItsConformer(Accessibility access, bool answered)
    {
        var key = Register(source.Class("Key", host, access));
        var given = new AbstractType("IGive<>", "Refusal", new Scope(host.Scope), host, null) { Modifiers = host.Modifiers };
        host.NestedTypes.Add(given);
        _ = Constrain(Register(given), key);
        var made = Register(source.Class("Lock", host));
        var conformer = Register(source.Class("Gives", host));
        conformer.BaseAbstractTypes.Add(new ConstructedType(given, [made]));

        Assert.Equal(answered, Emit(given).Contains("System.Func<Refusal.Host.Key, T> __construct_T_0 { get; }"));
        Assert.Equal(answered, Emit(conformer).Exists(line => line.StartsWith(
            "System.Func<Refusal.Host.Key, Refusal.Host.Lock> Refusal.Host.IGive<Refusal.Host.Lock>.__construct_T_0 => ", StringComparison.Ordinal)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void AGenericTakesTheFactoryOfASlotItsParameterReachesOnlyWhereTheSlotIsFactored(bool factored)
    {
        var (_, slot) = Slotted(source.Class("Key", host, Accessibility.Private));
        var receiver = new TypeParameter("W", 0, new Scope(null), null);
        receiver.ConstraintsList.Add(new TypeConstraint(slot.DeclaringType!));

        using var witnesses = ClosingWitnesses.Enter([], factoredParameters: factored ? [slot] : []);
        var taken = ConstructorWitnesses.Of([receiver]);

        Assert.Equal(factored ? ["System.Func<Key, __associated_0_0> __construct___associated_0_0_0"] : [], ConstructorWitnesses.Parameters(taken));
        Assert.Equal(taken, ConstructorWitnesses.Of([receiver]));
        Assert.Equal(factored, ConstraintEmitter.Lines([receiver], liftSlots: true).TrueForAll(line => !line.Contains("__IConstruct_", StringComparison.Ordinal)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Public, false)]
    [InlineData(Accessibility.Private, true)]
    public void AnAbstractReadsAConfinedFactoryOfItsSlotFromItsConformer(Accessibility access, bool answered)
    {
        var key = Register(source.Class("Key", host, access));
        var (contract, _) = Slotted(key);
        var conformer = Register(source.Class("Gives", host));
        conformer.BaseAbstractTypes.Add(contract);
        _ = source.Alias("Item", Register(source.Class("Lock", host)), conformer);

        Assert.Equal(answered, Emit(contract).Contains("System.Func<Refusal.Host.Key, Item> __construct_Item_0 { get; }"));
        Assert.Equal(answered, Emit(conformer).Exists(line => line.StartsWith(
            "System.Func<Refusal.Host.Key, Refusal.Host.Lock> Refusal.Host.IKeep<Refusal.Host.Lock>.__construct_Item_0 => ", StringComparison.Ordinal)));
        Assert.Equal(answered, !ConstructorConstraintInterfaces.Used());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConformerAnswersAFactoryThatTakesAnotherSlotThroughTheBoundThatSpellsIt()
    {
        var bound = Register(new AbstractType("IHeld", "Refusal", new Scope(host.Scope), host, null) { Modifiers = host.Modifiers with { Accessibility = Accessibility.Private } });
        var held = Register(source.Class("Held<>", host));
        _ = DeclarationFragments.Parameter(held, held.Scope, "X");
        held.BaseAbstractTypes.Add(bound);
        var (contract, slot) = Slotted(bound);
        var holding = new TypeSlot("Hold<>", 1, contract.Scope, contract);
        _ = DeclarationFragments.Parameter(holding, contract.Scope, "X");
        holding.ConstraintsList.Add(new TypeConstraint(bound));
        contract.TypeSlotsList.Insert(0, holding);
        slot.ConstraintsList.Clear();
        slot.ConstraintsList.Add(new ConstructorConstraint([new ConstructedType(holding, [source.Built.Type("Int32")])]));
        var conformer = Register(source.Class("Gives", host));
        conformer.BaseAbstractTypes.Add(contract);
        _ = source.Alias("Item", Register(source.Class("Lock", host)), conformer);
        var filled = source.Alias("Hold<>", held, conformer);
        filled.AliasedType = new ConstructedType(held, [DeclarationFragments.Parameter(filled, filled.Scope, "Y")]);

        var answer = Assert.Single(Emit(conformer), line => line.Contains("__construct_Item_0 =>", StringComparison.Ordinal));

        Assert.StartsWith("System.Func<Refusal.Host.IHeld, Refusal.Host.Lock> ", answer, StringComparison.Ordinal);
        Assert.EndsWith("((Refusal.Host.Held<int>)(object)__arg0_0);", answer, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "(__arg0_0) => new Refusal.Host.Lock<T>(__default_T, __arg0_0);")]
    [InlineData(true, "__default_T switch { var __default_Tǀheld => (__arg0_0) => new Refusal.Host.Lock<T>(__default_Tǀheld, __arg0_0) };")]
    public void AStructConformerCopiesOutTheWitnessItsFactoryPassesOn(bool isStruct, string factory)
    {
        var (contract, _) = Slotted(Register(source.Class("Key", host, Accessibility.Private)));
        var made = Register(source.Class("Lock<>", host));
        _ = DefaultConstrain(made);
        var conformer = Register<ConcreteType>(isStruct ? source.Struct("Gives<>") : source.Class("Gives<>"));
        conformer.BaseAbstractTypes.Add(contract);
        _ = source.Alias("Item", new ConstructedType(made, [DefaultConstrain(conformer)]), conformer);

        var answer = Assert.Single(Emit(conformer), line => line.Contains("__construct_Item_0 =>", StringComparison.Ordinal));

        Assert.EndsWith($"__construct_Item_0 => {factory}", answer, StringComparison.Ordinal);
    }

    private static TypeParameter DefaultConstrain(MemberType owner)
    {
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }

    private (AbstractType Contract, TypeSlot Slot) Slotted(IMistType input)
    {
        var contract = Register(new AbstractType("IKeep", "Refusal", new Scope(host.Scope), host, null) { Modifiers = host.Modifiers });
        host.NestedTypes.Add(contract);
        var slot = new TypeSlot("Item", 0, contract.Scope, contract);
        slot.ConstraintsList.Add(new ConstructorConstraint([input]));
        contract.TypeSlotsList.Add(slot);
        return (contract, slot);
    }

    private List<string> Emit(MemberType type)
    {
        var model = source.Built.Model;
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var witnesses = ClosingWitnesses.Enter(model, diagnostics);
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }

    private T Register<T>(T type) where T : MemberType
    {
        type.Assembly = self;
        _ = source.Built.Model.RegisterType(type);
        return type;
    }

    private static TypeParameter Constrain(MemberType owner, IMistType input)
    {
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        parameter.ConstraintsList.Add(new ConstructorConstraint([input]));
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }
}