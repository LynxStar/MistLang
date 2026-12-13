using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DerivedCloneEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType style = Class("Style", owned: true);
    private readonly StructType integer = new("Int32", "Standard", null, null, null);

    [Fact]
    public void AClassIsCopiedByMemberwiseCloneAndEachOwnedSlotIsReplacedByACopy()
    {
        var page = Class("Page", owned: true);
        var margin = Margin();
        AddField(page, "Title", style);
        AddField(page, "Footer", style, isReadonly: true);
        AddField(page, "Edge", margin);
        AddField(page, "Note", new UnionType([style, built.Type("Void")]));
        using var demand = Demand(page, style, margin, page);
        var emitted = EmitDeclaration(page);

        Assert.Contains("public global::Probe.Page Clone()", emitted);
        Assert.Contains("var copy = (global::Probe.Page)MemberwiseClone();", emitted);
        Assert.Contains("copy.__CloneSlots_Page();", emitted);
        Assert.Contains("this.Title = this.Title?.Clone()!;", emitted);
        Assert.Contains("global::System.Runtime.CompilerServices.Unsafe.AsRef(in this.Footer) = this.Footer?.Clone()!;", emitted);
        Assert.Contains("this.Edge = this.Edge.Clone();", emitted);
        Assert.Contains("this.Note = (this.Note is { } __present0 ? (global::Probe.Style?)(__present0?.Clone()!) : default(global::Probe.Style?));", emitted);
        Assert.Contains(": global::Standard.IClonable<global::Probe.Page>", emitted);
    }

    [Fact]
    public void AStructIsCopiedByValueAndItsOwnedFieldReplaced()
    {
        var margin = Margin();
        using var demand = Demand(margin, style, margin);
        var emitted = EmitDeclaration(margin);

        Assert.Contains("public global::Probe.Margin Clone()", emitted);
        Assert.Contains("var copy = this;", emitted);
        Assert.Contains("copy.Rule = copy.Rule?.Clone()!;", emitted);
        Assert.DoesNotContain("copy.Inset =", emitted);
    }

    [Fact]
    public void ASubclassOverridesItsBasesCloneWithItsOwnTypeAndCopiesOnlyItsOwnSlots()
    {
        var animalType = Class("Animal", owned: true);
        var dogType = Class("Dog", baseType: animalType);
        AddField(animalType, "Collar", style, owned: true);
        AddField(dogType, "Leash", style, owned: true);
        using var demand = Demand(animalType, style, animalType, dogType);
        var animal = EmitDeclaration(animalType);
        var dog = EmitDeclaration(dogType);

        Assert.Contains("public virtual global::Probe.Animal Clone()", animal);
        Assert.Contains("var copy = (global::Probe.Animal)MemberwiseClone();", animal);
        Assert.Contains("protected void __CloneSlots_Animal()", animal);
        Assert.Contains("public override global::Probe.Dog Clone()", dog);
        Assert.Contains("var copy = (global::Probe.Dog)base.Clone();", dog);
        Assert.Contains("copy.__CloneSlots_Dog();", dog);
        Assert.DoesNotContain("copy.__CloneSlots_Animal();", dog);
    }

    [Fact]
    public void AnOwnedSlotOfATypeParameterIsCopiedThroughItsArgumentsConformance()
    {
        var holder = Class("Holder<>", owned: true);
        var item = Parameter(holder, holder.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        AddField(holder, "Item", item, owned: true);
        using var demand = Demand(new ConstructedType(holder, [style]), style, holder);
        var emitted = EmitDeclaration(holder);

        Assert.Contains("this.Item = __CloneSlot(this.Item);", emitted);
        Assert.Contains("public global::Probe.Style Clone()", EmitDeclaration(style));
    }

    [Fact]
    public void ATypeNothingClonesKeepsItsEmissionWithoutCloneOrConformance()
    {
        var unreached = Class("Unreached");
        AddField(unreached, "Count", integer);
        using var demand = Demand(style, style, unreached);
        var emitted = EmitDeclaration(unreached);

        Assert.DoesNotContain("Clone", emitted);
        Assert.DoesNotContain("IClonable", emitted);
    }

    private StructType Margin()
    {
        var margin = new StructType("Margin", "Probe", null, null, At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = Public with { IsOwned = true },
        };
        AddField(margin, "Rule", style, owned: true);
        AddField(margin, "Inset", integer);
        return margin;
    }

    private static ClassType Class(string name, bool owned = false, ClassType? baseType = null)
    {
        return new ClassType(name, "Probe", null, null, At<BodyTypeTypeDeclarationNode>())
        {
            BaseType = baseType,
            Modifiers = Public with { IsOwned = owned },
        };
    }

    private static void AddField(ConcreteType owner, string name, IMistType type, bool isReadonly = false, bool owned = false)
    {
        owner.FieldsList.Add(new Field(name, type, owned ? OwnershipKind.Owned : OwnershipKind.Unrestricted, Public with { IsReadonly = isReadonly })
        {
            DeclaringType = owner,
        });
    }

    private IDisposable Demand(IMistType copied, params ConcreteType[] declarations)
    {
        var clonable = new AbstractType("IClonable<>", "Standard", null, null, null) { Modifiers = Public };
        var self = Parameter(clonable, clonable.Scope, "TSelf");
        _ = Method(clonable, "Clone", self);
        _ = built.Model.RegisterType(clonable);
        AddField(style, "Size", integer);
        foreach(var type in declarations)
        {
            IMistType itself = type.TypeParametersList.Count == 0 ? type : new ConstructedType(type, type.TypeParametersList);
            type.DerivedClone = new Method("Clone", itself, [], Public with { IsReadonly = true })
            {
                DeclaringType = type,
                IsDerivedClone = true,
            };
            var conformance = new ConstructedType(clonable, [itself]);
            type.BaseAbstractTypes.Add(conformance);
            type.DerivedCloneConformance = conformance;
        }

        var use = new CloneExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("shared", copied)));
        var unit = new CompilationUnit
        {
            SourcePath = "clones.mist",
            TopLevelMethod = new Method("Main", built.Type("Void"), [], Public)
            {
                Body = HandBuiltModel.Block(new ExpressionStatement(use)),
            },
        };
        unit.Types.AddRange(declarations);
        var assembly = built.Model.AddSelfAssembly("Probe");
        assembly.CompilationUnits.Add(unit);
        foreach(var type in declarations)
        {
            type.Assembly = assembly;
        }

        built.Model.Clones = new CloneDerivation(declarations);
        return CloneDemand.Enter(built.Model, _ => true);
    }

    private static string EmitDeclaration(ConcreteType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}