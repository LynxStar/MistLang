using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// abstract IMake<Q> { type Item : new(Q); }, whose filler nothing names as a type argument.
[Trait("Tier", "2")]
public sealed class SlotConstructorClosureTests
{
    private readonly HandBuiltModel built = new();
    private readonly CompilationUnit unit = new() { SourcePath = "makes.mist" };
    private readonly MistAssembly source;
    private readonly AbstractType contract = new("IMake<>", "Probe", new Scope(null), null, null);
    private readonly TypeParameter written;
    private readonly ClassType word;
    private readonly ConstructedType closed;

    public SlotConstructorClosureTests()
    {
        source = built.Model.AddSelfAssembly("Probe");
        source.CompilationUnits.Add(unit);
        written = new TypeParameter("Q", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(written);
        var slot = new TypeSlot("Item", 0, contract.Scope, contract);
        slot.ConstraintsList.Add(new ConstructorConstraint([written]));
        contract.TypeSlotsList.Add(slot);
        word = Declare("Word");
        word.ConstructorsList.Add(new Constructor("Word", word, [new Parameter("n", built.Type("Int32"))], DeclarationFragments.Public) { DeclaringType = word });
        closed = built.Interner.GetOrCreateConstructedType(contract, [built.Type("Int32")]);
        contract.Assembly = source;
        unit.Types.Add(contract);
    }

    [Fact]
    public void TheTypeThatFillsAConstructorConstrainedSlotImplementsTheInterfaceTheSlotIsConstrainedBy()
    {
        Fill(Declare("Words"));
        var receiver = new TypeParameter("T", 0, new Scope(null), null);
        receiver.ConstraintsList.Add(new TypeConstraint(closed));

        var constraint = Assert.Single(ConstraintEmitter.Parts(Assert.Single(SlotLift.Synthesized([receiver])), liftSlots: true));
        var lines = Emit(word);

        Assert.Equal("Mist.Emission.CSharp.__IConstruct_0<__associated_0_0, int>", constraint);
        Assert.Contains("public class Word : Mist.Emission.CSharp.__IConstruct_0<Word, int>", lines);
        Assert.Contains("public static Word __New(int arg0)", lines);
    }

    [Fact]
    public void ConformersThatFillTheSlotAlikeShareOneFactory_AndAnUnfilledTypeHasNone()
    {
        Fill(Declare("Words"));
        Fill(Declare("Others"));
        var plain = Declare("Plain");

        var closures = ConstraintClosureMap.Build(built.Model, new DiagnosticBag());

        Assert.Same(built.Type("Int32"), Assert.Single(Assert.Single(closures.For(word)).Factory));
        Assert.Empty(closures.For(plain));
    }

    [Fact]
    public void AConstructorConstraintOverASiblingSlotIsClosedOnWhatFillsTheSibling()
    {
        var slot = contract.TypeSlotsList[0];
        var key = new TypeSlot("Key", 0, contract.Scope, contract);
        contract.TypeSlotsList.Insert(0, key);
        slot.ConstraintsList.Clear();
        slot.ConstraintsList.Add(new ConstructorConstraint([key]));
        var words = Declare("Words");
        Fill(words);
        words.NestedTypes.Add(new TypeAlias("Key", "Probe", new Scope(null), words, null!) { AliasedType = built.Type("Int32") });
        var receiver = new TypeParameter("T", 0, new Scope(null), null);
        receiver.ConstraintsList.Add(new TypeConstraint(closed));

        var constraint = Assert.Single(ConstraintEmitter.Parts(SlotLift.Synthesized([receiver])[1], liftSlots: true));

        Assert.Equal("Mist.Emission.CSharp.__IConstruct_0<__associated_0_1, __associated_0_0>", constraint);
        Assert.Contains("public class Word : Mist.Emission.CSharp.__IConstruct_0<Word, int>", Emit(word));
    }

    [Theory]
    [InlineData(false, "__IConstruct_Probe_dIHeld<Word>", "Probe.IHeld")]
    [InlineData(true, "__IConstruct_0b<Word, Probe.IHeld<int>>", "Probe.IHeld<int>")]
    public void AConstructorConstraintOverASlotWithTypeParametersIsAnsweredThroughTheBoundThatSpellsTheSlot(bool overTheAbstractsParameter, string answered, string input)
    {
        var declared = new AbstractType(overTheAbstractsParameter ? "IHeld<>" : "IHeld", "Probe", new Scope(null), null, null) { Assembly = source, Modifiers = DeclarationFragments.Public };
        IMistType bound = declared;
        MistType inherited = declared;
        if(overTheAbstractsParameter)
        {
            _ = DeclarationFragments.Parameter(declared, declared.Scope, "W");
            bound = new ConstructedType(declared, [written]);
            inherited = new ConstructedType(declared, [built.Type("Int32")]);
        }

        var held = Declare("Held<>");
        _ = DeclarationFragments.Parameter(held, held.Scope, "X");
        held.BaseAbstractTypes.Add(inherited);
        var holding = new TypeSlot("Hold<>", 0, contract.Scope, contract);
        _ = DeclarationFragments.Parameter(holding, contract.Scope, "X");
        holding.ConstraintsList.Add(new TypeConstraint(bound));
        contract.TypeSlotsList.Insert(0, holding);
        contract.TypeSlotsList[1].ConstraintsList.Clear();
        contract.TypeSlotsList[1].ConstraintsList.Add(new ConstructorConstraint([new ConstructedType(holding, [built.Type("Int32")])]));
        word.ConstructorsList[0].ParametersList[0].Type = new ConstructedType(held, [built.Type("Int32")]);
        var words = Declare("Words");
        Fill(words);
        var alias = new TypeAlias("Hold<>", "Probe", new Scope(null), words, null!);
        alias.AliasedType = new ConstructedType(held, [DeclarationFragments.Parameter(alias, alias.Scope, "Y")]);
        words.NestedTypes.Add(alias);

        var lines = Emit(word);

        Assert.Contains($"public class Word : Mist.Emission.CSharp.{answered}", lines);
        Assert.Contains($"public static Word __New({input} arg0)", lines);
        Assert.Contains("return new Word((Probe.Held<int>)(object)arg0);", lines);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlotWhoseBoundReachesASecondConstructorIsBuiltThroughTheConformersFactory(bool second)
    {
        var bound = new AbstractType("IHeld", "Probe", new Scope(null), null, null) { Assembly = source, Modifiers = DeclarationFragments.Public };
        var held = Declare("Held<>");
        _ = DeclarationFragments.Parameter(held, held.Scope, "X");
        held.BaseAbstractTypes.Add(bound);
        var holding = new TypeSlot("Hold<>", 0, contract.Scope, contract);
        _ = DeclarationFragments.Parameter(holding, contract.Scope, "X");
        holding.ConstraintsList.Add(new TypeConstraint(bound));
        contract.TypeSlotsList.Insert(0, holding);
        contract.TypeSlotsList[1].ConstraintsList.Clear();
        contract.TypeSlotsList[1].ConstraintsList.Add(new ConstructorConstraint([new ConstructedType(holding, [built.Type("Int32")])]));
        word.ConstructorsList[0].ParametersList[0].Type = new ConstructedType(held, [built.Type("Int32")]);
        if(second)
        {
            word.ConstructorsList.Add(new Constructor("Word", word, [new Parameter("n", bound)], DeclarationFragments.Public) { DeclaringType = word });
        }

        var words = Declare("Words");
        Fill(words);
        var alias = new TypeAlias("Hold<>", "Probe", new Scope(null), words, null!);
        alias.AliasedType = new ConstructedType(held, [DeclarationFragments.Parameter(alias, alias.Scope, "Y")]);
        words.NestedTypes.Add(alias);

        using var witnesses = ClosingWitnesses.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(second, Emit(words).Exists(line => line.StartsWith("System.Func<Probe.IHeld, Probe.Word> ", StringComparison.Ordinal)
            && line.EndsWith("((Probe.Held<int>)(object)__arg0_0);", StringComparison.Ordinal)));
        Assert.Equal(!second, Emit(word).Contains("public static Word __New(Probe.IHeld arg0)"));
    }

    [Theory]
    [InlineData("Item", true, true)]
    [InlineData("Item", false, false)]
    [InlineData("Item<>", true, true)]
    [InlineData("Item<>", false, true)]
    public void AFillerClosesItsOwnConstructorConstraint_AndOnlyAPlainSlotRefusesAForeignArgument(string slotName, bool declaredInMist, bool admitted)
    {
        contract.TypeSlotsList.Clear();
        var slot = new TypeSlot(slotName, 0, contract.Scope, contract);
        contract.TypeSlotsList.Add(slot);
        var pair = Declare("Pair<>");
        DeclarationFragments.Parameter(pair, pair.Scope, "K").ConstraintsList.Add(new ConstructorConstraint([built.Type("Int32")]));
        var words = Declare("Words");
        words.BaseAbstractTypes.Add(closed);
        var alias = new TypeAlias(slotName, "Probe", new Scope(null), words, null!) { AliasedType = new ConstructedType(pair, [declaredInMist ? word : built.Type("String")]) };
        words.NestedTypes.Add(alias);
        if(slotName == "Item<>")
        {
            _ = DeclarationFragments.Parameter(slot, contract.Scope, "X");
            _ = DeclarationFragments.Parameter(alias, alias.Scope, "Y");
        }

        var diagnostics = new DiagnosticBag();
        var closures = ConstraintClosureMap.Build(built.Model, diagnostics);

        Assert.Equal(declaredInMist ? 1 : 0, closures.For(word).Count);
        Assert.Equal(admitted ? [] : ["MIST0016"], diagnostics.ToImmutableArray().Select(finding => finding.Number.Value));
    }

    private ClassType Declare(string name)
    {
        var type = new ClassType(name, "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()) { Assembly = source, Modifiers = DeclarationFragments.Public };
        unit.Types.Add(type);
        return type;
    }

    private void Fill(ClassType conformer)
    {
        conformer.BaseAbstractTypes.Add(closed);
        conformer.NestedTypes.Add(new TypeAlias("Item", "Probe", new Scope(null), conformer, null!) { AliasedType = word });
    }

    private List<string> Emit(ClassType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}