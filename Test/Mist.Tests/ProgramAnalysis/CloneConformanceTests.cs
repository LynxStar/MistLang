using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class CloneConformanceTests
{
    private readonly CloneFragments f = new();

    [Fact]
    public void AnOwnedTypesCloneThatDoesNotReturnOwnedDoesNotFillIClonable()
    {
        var diagnostic = Assert.Single(Conform(Class("Engine", owned: true), ownedReturn: false));

        Assert.Equal("MIST0186", diagnostic.Number.Value);
        Assert.Contains("'owned Engine Clone()'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("owned-type-owned-clone")]
    [InlineData("ordinary-type-plain-clone")]
    [InlineData("ordinary-type-owned-clone")]
    [InlineData("copyable-owned-struct-plain-clone")]
    public void AFillerThatKeepsTheSlotsPromiseFillsIClonable(string shape)
    {
        var point = new StructType("Point", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(37))
        {
            Modifiers = Public with { IsOwned = true, IsReadonly = true },
        };
        _ = Constructor(point);

        var found = shape switch
        {
            "owned-type-owned-clone" => Conform(Class("Engine", owned: true), ownedReturn: true),
            "ordinary-type-plain-clone" => Conform(Class("Cache"), ownedReturn: false),
            "ordinary-type-owned-clone" => Conform(Class("Cache"), ownedReturn: true),
            _ => Conform(point, ownedReturn: false),
        };

        Assert.Empty(found);
    }

    [Theory]
    [InlineData("a method nothing answers", "MIST0189")]
    [InlineData("a set the mapped property lacks", "MIST0188")]
    [InlineData("a set the mapped property has", null)]
    [InlineData("a type nothing names", "MIST0191")]
    [InlineData("a type the source names", null)]
    [InlineData("a class the source names a value for", "MIST0192")]
    public void AWithBlockThatLeavesANewtypeWithoutAnImplementationIsRefusedAtTheBlock(string asked, string? expected)
    {
        var (clone, contract, block) = MappedClone(asked);

        var found = Restricted(clone, contract);

        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(DiagnosticHelper.ResolveLocation(block).Location, diagnostic.Location));
    }

    [Fact]
    public void AWithBlockIsNotJudgedByThePassOfAnotherNewtype()
    {
        var (clone, _, _) = MappedClone("a method nothing answers");
        var (other, contract, _) = MappedClone("a set the mapped property has");
        other.ConformancesList.AddRange(clone.ConformancesList);

        Assert.Empty(Restricted(other, contract));
    }

    private (ClassType Clone, AbstractType Contract, NewtypeDeclarationNode Block) MappedClone(string asked)
    {
        var source = Class("Source");
        var clone = new ClassType("Copy", "Probe", new Scope(null), null, source.DeclarationNode)
        {
            Modifiers = Public,
            CloneSource = source,
            CloneSourceType = source,
            NewtypeDeclaration = DeclarationFragments.At<NewtypeDeclarationNode>(60),
        };
        var contract = new AbstractType("ICount", "Probe", new Scope(null), null, null) { Modifiers = Public };
        var block = DeclarationFragments.At<NewtypeDeclarationNode>(90);
        List<PropertyMapping> mapped = [];
        switch(asked)
        {
            case "a method nothing answers":
                contract.MethodsList.Add(new Method("Missing", f.Int, [], Public) { DeclaringType = contract });
                break;
            case "a type nothing names":
            case "a type the source names":
            case "a class the source names a value for":
                contract.TypeSlotsList.Add(new TypeSlot("Item", 0, contract.Scope, contract));
                break;
            default:
                var slot = Counter(contract, "Count", new PropertyAccessor());
                contract.PropertiesList.Add(slot);
                var total = Counter(clone, "Total", asked.EndsWith("has", StringComparison.Ordinal) ? new PropertyAccessor() : null);
                clone.PropertiesList.Add(total);
                mapped.Add(new PropertyMapping(total, slot, contract));
                break;
        }

        if(asked.Contains("the source names", StringComparison.Ordinal))
        {
            contract.TypeSlotsList[0].ConstraintsList.AddRange(asked.StartsWith("a class", StringComparison.Ordinal) ? [new KeywordConstraint(TypeParameterConstraintKind.Class)] : []);
            source.NestedTypes.Add(new TypeAlias("Item", "Probe", new Scope(null), source, DeclarationFragments.At<TypeAliasDeclarationNode>(37)) { AliasedType = f.Int });
        }

        clone.ConformancesList.Add(new ConformanceDeclaration(clone, contract, "Probe", mapped, [], block));
        return (clone, contract, block);
    }

    private Property Counter(MemberType owner, string name, PropertyAccessor? setter)
    {
        return new Property(name, f.Int, Public) { DeclaringType = owner, Getter = new PropertyAccessor(), Setter = setter };
    }

    private IReadOnlyList<Diagnostic> Restricted(ConcreteType clone, AbstractType contract)
    {
        _ = f.Model.Model.RegisterType(contract);
        var diagnostics = new DiagnosticBag();
        var analyzer = new ConformanceAnalyzer();
        analyzer.Analyze(new AnalysisContext(
            f.Model.Model, new AnalysisScope([clone], [], [], [], RestrictToScope: true), [], new Dictionary<object, SourceRoot>(), new Dictionary<object, Expression>(),
            new HashSet<string>(StringComparer.Ordinal) { "hand-built.mist" }, diagnostics, analyzer.Id, CloneConversionRefusals.None, new FlowGraphs()));
        return diagnostics.ToImmutableArray();
    }

    private IReadOnlyList<Diagnostic> Conform(ConcreteType type, bool ownedReturn)
    {
        type.BaseAbstractTypes.Add(f.ClonableOf(type));
        type.MethodsList.Add(new Method("Clone", type, [], Public with { IsOwned = ownedReturn })
        {
            DeclaringType = type,
            DeclarationNode = HandBuiltModel.Node(37),
            Body = HandBuiltModel.Block(Return(New(type))),
        });
        return f.Model.Analyze(new ConformanceAnalyzer(), types: [f.Clonable, type]);
    }
}