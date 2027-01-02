using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class IndexerPlanTests
{
    [Fact]
    public void TheSelectedAssemblySuppliesTheBuildersPlan()
    {
        var target = typeof(IndexerPlanTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.Equal(target, typeof(IndexerPlan).Assembly.GetName().Name);
        Assert.Equal(target, typeof(IndexerReads).Assembly.GetName().Name);
        Assert.Contains(typeof(IIndexerFacts), typeof(IndexerBuilder).GetInterfaces());
        Assert.Same(typeof(IndexerPlan).Assembly, typeof(IIndexerFacts).Assembly);
    }

    [Theory]
    [InlineData("auto", false, false, "BuildGetter", "Auto")]
    [InlineData("auto", true, false, "BuildGetter", "None")]
    [InlineData("auto", false, true, "BuildGetter", "None")]
    [InlineData("body", false, true, "BuildSetter", "Body")]
    [InlineData("init", false, true, "RejectInitAndClearSetter", "None")]
    [InlineData("unknown", false, true, "Ignore", "None")]
    public void RecoveryKeepsOnlyBuildableAccessors(string form, bool isAbstract, bool intrinsic, string action, string refusal)
    {
        var shape = form switch
        {
            "auto" => AccessorShape.Read(new AutoGetAccessorAccessorDeclarationNode()),
            "body" => AccessorShape.Read(new BlockSetAccessorAccessorDeclarationNode()),
            "init" => AccessorShape.Read(new ExpressionInitAccessorAccessorDeclarationNode()),
            _ => default,
        };
        var plan = new IndexerPlan(new MemberModifiers { IsIntrinsic = intrinsic }, isAbstract);

        var step = plan.Decide(shape);

        Assert.Equal(action, step.Action.ToString());
        Assert.Equal(refusal, step.Refusal.ToString());
    }

    [Theory]
    [InlineData(false, false, true, false, true)]
    [InlineData(true, true, true, false, true)]
    [InlineData(true, false, false, false, true)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, false, true, true, true)]
    public void OnlyByValueReadsOfTheReceiversSlotConsultQualifiedStorage(
        bool getter, bool byRef, bool sameSlot, bool copy, bool include)
    {
        var slot = new TypeParameter("T", 0, new Scope(null), null);
        var other = new TypeParameter("T", 0, new Scope(null), null);
        var storage = new QualifiedType(sameSlot ? slot : other, OwnershipKind.Borrowed);
        var facts = new Facts(slot, copy);

        var result = IndexerReads.Publish(getter, byRef, slot, storage, facts);

        Assert.Equal(include, result.Include);
        Assert.Null(result.ReadCondition);
        Assert.Equal(getter && !byRef, facts.SlotRequested);
        Assert.Same(getter && !byRef && sameSlot ? storage : null, facts.Read);
    }

    private sealed class Facts(ITypeParameter slot, bool copy) : IIndexerFacts
    {
        public bool SlotRequested { get; private set; }
        public IMistType? Read { get; private set; }

        public ITypeParameter Slot(IMistType host)
        {
            SlotRequested = true;
            return slot;
        }

        public IMistType Storage(IMistType declared)
        {
            return declared;
        }

        public OwnershipKind Mode(IMistType host)
        {
            return OwnershipKind.Borrowed;
        }

        public bool HasNoDiscipline(ITypeParameter parameter)
        {
            throw new InvalidOperationException();
        }

        public bool CanCopyOrAlias(IMistType host, IMistType storage)
        {
            Read = storage;
            return copy;
        }
    }
}