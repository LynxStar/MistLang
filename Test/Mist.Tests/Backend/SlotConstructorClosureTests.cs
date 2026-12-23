using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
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