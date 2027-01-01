using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "3")]
public sealed class DerivedClonePurityTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("copyable", true, true)]
    [InlineData("pure clone", true, true)]
    [InlineData("readonly clone", true, false)]
    [InlineData("unmarked clone", false, false)]
    public void DerivedCloneKeepsThePromisesOfTheSlotsItCopies(string shape, bool readOnly, bool local)
    {
        var holder = Declared("Holder", new MemberModifiers { IsOwned = true });
        if(shape == "copyable")
        {
            _ = Hold(holder, "Item", f.Int32);
        }
        else
        {
            _ = Hold(holder, "Item", f.Engine);
            var modifiers = DeclarationFragments.Public with
            {
                IsOwned = true,
                IsPure = shape == "pure clone",
                IsLocal = shape == "pure clone",
                IsReadonly = shape == "readonly clone",
            };
            f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], modifiers) { DeclaringType = f.Engine });
        }

        var derived = Derive(holder);
        var inference = Inference([holder, f.Engine]);

        Assert.Equal(new Promise(readOnly, local, false), inference.Of(derived));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGenericFieldCopiesThroughItsClonableSlot(bool keepsPromises)
    {
        var clonable = new AbstractType("IClonable<>", "Standard", new Scope(null), null, null);
        var self = DeclarationFragments.Parameter(clonable, clonable.Scope, "TSelf");
        var slot = new Method("Clone", self, [], DeclarationFragments.Public) { DeclaringType = clonable };
        clonable.MethodsList.Add(slot);

        var holder = Declared("Holder<>", new MemberModifiers { IsOwned = true });
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        parameter.ConstraintsList.Add(new TypeConstraint(f.Model.Interner.GetOrCreateConstructedType(clonable, [parameter])));
        _ = Hold(holder, "Item", parameter);

        var modifiers = DeclarationFragments.Public with { IsOwned = true, IsReadonly = keepsPromises, IsLocal = keepsPromises };
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], modifiers) { DeclaringType = f.Engine });
        f.Engine.BaseAbstractTypes.Add(f.Model.Interner.GetOrCreateConstructedType(clonable, [f.Engine]));

        var selfType = f.Model.Interner.GetOrCreateConstructedType(holder, [parameter]);
        var derived = Derive(holder, selfType);
        holder.BaseAbstractTypes.Add(f.Model.Interner.GetOrCreateConstructedType(clonable, [selfType]));
        var inference = Inference([clonable, holder, f.Engine]);
        var expected = new Promise(keepsPromises, keepsPromises, false);

        Assert.Equal(expected, inference.Of(derived));
        Assert.Equal(expected, inference.Of(slot));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APropertyAffectsTheCloneOnlyWhenItsBackingStorageIsCopied(bool hasStorage)
    {
        var holder = Declared("Holder", new MemberModifiers { IsOwned = true });
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public) { DeclaringType = f.Engine });
        holder.PropertiesList.Add(new Property("Item", f.Engine, DeclarationFragments.Public)
        {
            DeclaringType = holder,
            Getter = hasStorage
                ? new PropertyAccessor { IsAuto = true }
                : new PropertyAccessor { ExpressionBody = HandBuiltModel.Literal(f.Engine) },
        });
        var derived = Derive(holder);
        var inference = Inference([holder, f.Engine]);

        Assert.Equal(new Promise(!hasStorage, !hasStorage, false), inference.Of(derived));
    }

    [Fact]
    public void ABaseCloneIncludesTheStorageOfTheActualSubclass()
    {
        var parent = Declared("Parent", new MemberModifiers { IsOwned = true });
        var child = Declared("Child", new MemberModifiers { IsOwned = true });
        child.BaseType = parent;
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public) { DeclaringType = f.Engine });
        _ = Hold(child, "Item", f.Engine);
        var parentClone = Derive(parent);
        _ = Derive(child);
        var inference = Inference([parent, child, f.Engine]);

        Assert.Equal(Promise.None, inference.Of(parentClone));
    }

    private static Method Derive(ConcreteType holder, IMistType? self = null)
    {
        var derived = new Method("Clone", self ?? holder, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = holder, IsDerivedClone = true };
        holder.DerivedClone = derived;
        return derived;
    }

    private PurityInference Inference(MistType[] types)
    {
        return new PurityInference(new FlowGraphs(), new AnalysisScope(types, [], [], []), f.Model.Interner, new CloneDerivation(types));
    }
}