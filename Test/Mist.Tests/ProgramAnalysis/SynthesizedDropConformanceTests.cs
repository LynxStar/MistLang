using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "3")]
public sealed class SynthesizedDropConformanceTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStoredClosedTypeMeetsOnlyTheReleasePromisesOfItsReachableSubclasses(bool compatible)
    {
        var slot = new Method("Drop", f.Void, [], DeclarationFragments.Public with { IsPure = true })
        {
            DeclaringType = f.Reader,
        };
        f.Reader.MethodsList.Add(slot);
        var linear = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var parent = Declared("Parent<>", linear);
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        var child = Declared("Child", linear);
        var interner = f.Model.Interner;
        var stored = interner.GetOrCreateConstructedType(parent, [f.Int32]);
        child.BaseType = compatible ? stored : interner.GetOrCreateConstructedType(parent, [HandBuiltModel.Struct("Boolean")]);
        child.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = child });
        f.Token.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public with { IsPure = true }) { DeclaringType = f.Token });
        _ = Hold(parent, "Token", f.Token);
        var holder = Declared("Holder", linear);
        holder.BaseAbstractTypes.Add(f.Reader);
        _ = Hold(holder, "Item", stored);

        MistType[] types = [f.Reader, holder, parent, child, f.Token];
        var findings = f.Model.Analyze(new ConformanceAnalyzer(), types: types);
        var inference = new PurityInference(new FlowGraphs(), new AnalysisScope(types, [], [], []), interner);

        Assert.Equal(!compatible, inference.ThroughSlot(slot, holder).Pure);
        if(compatible)
        {
            Assert.Equal("MIST0144", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnOpenShapeOrConstraintCountsTheGenericSubclassRelease(bool constrained, bool compatible)
    {
        AssertImpureRelease(f.GenericReceiver(constrained, compatible));
    }

    [Theory]
    [InlineData("int")]
    [InlineData("bool | int")]
    [InlineData("int | string")]
    [InlineData("string")]
    public void AUnionBaseArgumentCountsTheSubclassRelease(string argument)
    {
        AssertImpureRelease(f.UnionReceiver(argument));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASubclassStillAffectsTheSynthesizedReleaseWhenTheStoredTypeErasesAnArrayLength(bool eraseLength)
    {
        var length = eraseLength ? (MistType)new UnknownValueType(f.Int32) : new LiftedType(f.Int32, 1L);

        AssertImpureRelease(f.ArrayReceiver(length), synthesizesChildDrop: true);
    }

    private void AssertImpureRelease(
        (ClassType Child, ConstructedType Stored, MistType[] Family) receiver, bool synthesizesChildDrop = false)
    {
        var (child, stored, family) = receiver;
        var linear = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var leaf = Declared("Leaf", linear);
        leaf.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public with { IsPure = true }) { DeclaringType = leaf });
        _ = Hold((ClassType)stored.Definition, "Leaf", leaf);

        var impure = child;
        if(synthesizesChildDrop)
        {
            impure = Declared("Dirty", linear);
            _ = Hold(child, "Dirty", impure);
            family = [.. family, impure];
        }

        AddImpureDrop(impure);
        var slot = new Method("Drop", f.Void, [], DeclarationFragments.Public with { IsPure = true }) { DeclaringType = f.Reader };
        f.Reader.MethodsList.Add(slot);
        var holder = Declared("Holder", linear);
        holder.BaseAbstractTypes.Add(f.Reader);
        _ = Hold(holder, "Item", stored);

        MistType[] types = [.. family, f.Reader, holder, leaf];
        var inference = new PurityInference(new FlowGraphs(), new AnalysisScope(types, [], [], []), f.Model.Interner);
        var findings = f.Model.Analyze(new ConformanceAnalyzer(), types: types);

        Assert.False(inference.ThroughSlot(slot, holder).Pure);
        Assert.Equal("MIST0144", Assert.Single(findings).Number.Value);
    }

    private void AddImpureDrop(ClassType owner)
    {
        var counter = new Field("Count", f.Int32, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = owner };
        owner.FieldsList.Add(counter);
        owner.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(),
                new FieldReferenceExpression(HandBuiltModel.Node(), counter), HandBuiltModel.Literal(f.Int32, 1L), f.Int32))),
        });
    }

    [Fact]
    public void AGenericSubclassReleasesItsStorageWithTheArgumentsInferredFromTheBase()
    {
        var slot = new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Reader };
        f.Reader.MethodsList.Add(slot);
        var linear = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var parent = Declared("Parent<>", linear);
        var parentItem = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        parentItem.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var child = Declared("Child<>", linear);
        var childItem = DeclarationFragments.Parameter(child, child.Scope, "U");
        childItem.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var interner = f.Model.Interner;
        child.BaseType = interner.GetOrCreateConstructedType(parent, [childItem]);
        _ = Hold(parent, "First", parentItem);
        _ = Hold(child, "Second", childItem);
        var token = Declared("Token", linear);
        token.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public with { IsPure = true }) { DeclaringType = token });
        var holder = Declared("Holder", linear);
        holder.BaseAbstractTypes.Add(f.Reader);
        _ = Hold(holder, "Item", interner.GetOrCreateConstructedType(parent, [token]));

        var inference = new PurityInference(new FlowGraphs(), new AnalysisScope([f.Reader, holder, parent, child, token], [], [], []), interner);

        Assert.Equal(new Promise(true, false, true), inference.Of(slot));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnAbstractDropKeepsOnlyThePromisesOfTheSynthesizedRelease(bool pureDrop, bool propertyStorage)
    {
        var slot = new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Reader };
        f.Reader.MethodsList.Add(slot);
        var holder = Declared("Holder", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        holder.BaseAbstractTypes.Add(f.Reader);
        var drop = new Method("Drop", f.Void, [], DeclarationFragments.Public with { IsPure = pureDrop }) { DeclaringType = f.Token };
        f.Token.MethodsList.Add(drop);

        if(propertyStorage)
        {
            holder.PropertiesList.Add(new Property("Item", f.Token, DeclarationFragments.Public)
            {
                DeclaringType = holder,
                Getter = new PropertyAccessor { IsAuto = true },
            });
        }
        else
        {
            _ = Hold(holder, "Item", f.Token);
        }

        var inference = new PurityInference(new FlowGraphs(), new AnalysisScope([f.Reader, holder, f.Token], [], [], []), f.Model.Interner);

        Assert.Equal(new Promise(pureDrop, false, pureDrop), inference.Of(slot));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void AFiniteRecursiveReleaseMeetsThePromisesOfEveryClosedType(bool otherClosing, bool pureLeaf)
    {
        var slot = new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Reader };
        f.Reader.MethodsList.Add(slot);
        var holder = Declared("Holder", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        holder.BaseAbstractTypes.Add(f.Reader);
        var nextItem = Declared("NextItem", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        f.Token.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public with { IsPure = true }) { DeclaringType = f.Token });
        nextItem.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public with { IsPure = pureLeaf }) { DeclaringType = nextItem });

        var node = Declared("Node<>", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var item = DeclarationFragments.Parameter(node, node.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var first = f.Model.Interner.GetOrCreateConstructedType(node, [f.Token]);
        var next = f.Model.Interner.GetOrCreateConstructedType(node, [otherClosing ? nextItem : f.Token]);
        _ = Hold(node, "Next", new UnionType([next, f.Void]));
        _ = Hold(node, "Item", item);
        _ = Hold(holder, "List", first);

        var inference = new PurityInference(new FlowGraphs(), new AnalysisScope([f.Reader, holder, node, f.Token, nextItem], [], [], []), f.Model.Interner);

        Assert.Equal(new Promise(pureLeaf, false, pureLeaf), inference.Of(slot));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheReleaseDistinguishesFixedAlternativesFromAnExpandingConstruction(bool expands)
    {
        var slot = new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Reader };
        f.Reader.MethodsList.Add(slot);
        var holder = Declared("Holder", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        holder.BaseAbstractTypes.Add(f.Reader);
        f.Token.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public with { IsPure = true }) { DeclaringType = f.Token });

        var wrapper = Declared("Wrapper<>", new MemberModifiers());
        _ = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "T");
        var node = Declared("Node<>", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var item = DeclarationFragments.Parameter(node, node.Scope, "T");
        var interner = f.Model.Interner;
        var first = interner.GetOrCreateConstructedType(wrapper, [f.Int32]);
        var second = interner.GetOrCreateConstructedType(wrapper, [first]);
        var third = interner.GetOrCreateConstructedType(wrapper, [second]);
        var next = expands
            ? new UnionType([interner.GetOrCreateConstructedType(node, [interner.GetOrCreateConstructedType(wrapper, [item])]), f.Void])
            : new UnionType([interner.GetOrCreateConstructedType(node, [second]), interner.GetOrCreateConstructedType(node, [third]), f.Void]);
        _ = Hold(node, "Next", next);
        _ = Hold(node, "Item", f.Token);
        _ = Hold(holder, "List", interner.GetOrCreateConstructedType(node, [first]));

        var inference = new PurityInference(new FlowGraphs(), new AnalysisScope([f.Reader, holder, node, wrapper, f.Token], [], [], []), interner);

        Assert.Equal(expands ? Promise.None : new Promise(true, false, true), inference.Of(slot));
    }

    [Theory]
    [InlineData("pure", true, null)]
    [InlineData("pure", false, "MIST0144,MIST0187")]
    [InlineData("readonly", true, null)]
    [InlineData("readonly", false, "MIST0187")]
    [InlineData("local", true, null)]
    [InlineData("local", false, "MIST0144")]
    public void ACompatibleSynthesizedDropMustKeepTheSlotsDeclaredPromise(string promise, bool keepsPromise, string? expected)
    {
        var modifiers = DeclarationFragments.Public with
        {
            IsPure = promise == "pure",
            IsReadonly = promise is "pure" or "readonly",
            IsLocal = promise == "local",
        };
        var holder = Declared("Holder", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        f.Reader.MethodsList.Add(new Method("Drop", f.Void, [], modifiers) { DeclaringType = f.Reader });
        holder.BaseAbstractTypes.Add(f.Reader);
        f.Token.MethodsList.Add(new Method("Drop", f.Void, [], keepsPromise ? modifiers : DeclarationFragments.Public) { DeclaringType = f.Token });
        _ = Hold(holder, "Item", f.Token);

        var findings = f.Model.Analyze(new ConformanceAnalyzer(), types: [f.Reader, holder, f.Token]);

        Assert.Equal(expected?.Split(',') ?? [], findings.Select(finding => finding.Number.Value).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASlotWithADefaultBodyBindsTheSynthesizedDropThatFillsItToItsPromise(bool keepsPromise)
    {
        var pure = DeclarationFragments.Public with { IsPure = true, IsReadonly = true };
        f.Reader.MethodsList.Add(new Method("Drop", f.Void, [], pure) { DeclaringType = f.Reader, Body = HandBuiltModel.Block() });
        var holder = Declared("Holder", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        holder.BaseAbstractTypes.Add(f.Reader);
        f.Token.MethodsList.Add(new Method("Drop", f.Void, [], keepsPromise ? pure : DeclarationFragments.Public) { DeclaringType = f.Token });
        _ = Hold(holder, "Item", f.Token);

        var findings = f.Model.Analyze(new ConformanceAnalyzer(), types: [f.Reader, holder, f.Token]);

        Assert.Equal(keepsPromise ? [] : ["MIST0144", "MIST0187"], findings.Select(finding => finding.Number.Value).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACallThroughASlotWithADefaultBodyReachesTheSynthesizedDropThatFillsIt(bool pureRelease)
    {
        var slot = new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Reader, Body = HandBuiltModel.Block() };
        f.Reader.MethodsList.Add(slot);
        var holder = Declared("Holder", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        holder.BaseAbstractTypes.Add(f.Reader);
        f.Token.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public with { IsPure = pureRelease }) { DeclaringType = f.Token });
        _ = Hold(holder, "Item", f.Token);

        var inference = new PurityInference(new FlowGraphs(), new AnalysisScope([f.Reader, holder, f.Token], [], [], []), f.Model.Interner);

        Assert.Equal(pureRelease, inference.Of(slot).Pure);
    }

    [Theory]
    [InlineData("synthetic", null)]
    [InlineData("overload", "MIST0184")]
    [InlineData("different result", "MIST0184")]
    [InlineData("different passing", "MIST0184")]
    public void OnlyACompatibleDropFillsTheSlot(string shape, string? expected)
    {
        var holder = Declared("Holder", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var modifiers = DeclarationFragments.Public with { IsRef = shape == "different passing" };
        f.Reader.MethodsList.Add(new Method("Drop", shape == "different result" ? f.Int32 : f.Void, [], modifiers) { DeclaringType = f.Reader });
        holder.BaseAbstractTypes.Add(f.Reader);

        if(shape == "overload")
        {
            holder.MethodsList.Add(new Method("Drop", f.Void, [new Parameter("n", f.Int32)], DeclarationFragments.Public) { DeclaringType = holder });
        }
        else
        {
            f.Token.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Token });
            _ = Hold(holder, "Item", f.Token);
        }

        var findings = f.Model.Analyze(new ConformanceAnalyzer(), types: [f.Reader, holder, f.Token]);

        if(expected is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(expected, Assert.Single(findings).Number.Value);
        }
    }
}