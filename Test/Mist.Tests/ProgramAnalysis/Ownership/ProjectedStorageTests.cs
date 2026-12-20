using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis.Ownership;

public sealed class ProjectedStorageTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAutomaticStorageSuppliesTheOwnedTier(bool automatic)
    {
        var property = Storage(OwnershipKind.Owned, automatic);
        var site = DeclarationSites.Site(property);
        Assert.Equal(automatic ? null : TierFault.NoTierPosition, DeclarationTiers.Judge(site, new CloneDerivation([])));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    [InlineData(OwnershipKind.ReadonlyRef)]
    public void AProjectedLeaseStoresItsReferent(OwnershipKind mode)
    {
        var property = Storage(mode);
        var type = Assert.IsType<ClassType>(property.DeclaringType);
        Assert.Empty(OwnedFieldTypes.Of(type, new CloneDerivation([])));
        Assert.Same(type.DisciplineSlot, BorrowedElements.CaptureTarget(new PropertyReferenceExpression(Node(), property)));
        Assert.Null(BorrowedElements.CaptureTarget(new PropertyReferenceExpression(Node(), Storage(mode, false))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void CleanupSelectsStorageAfterClosingTheParameter()
    {
        var property = Storage(OwnershipKind.Owned);
        var type = Assert.IsType<ClassType>(property.DeclaringType);
        var slot = type.DisciplineSlot!;
        type.FieldsList.Add(new Field("item", slot, default, default) { DeclaringType = type });
        Assert.Equal(2, DropInsertion.DroppableStorage(type).Count);
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.Empty.With(slot, Class("Plain")));
        Assert.Empty(DropInsertion.DroppableStorage(type));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void RetainingAPropertyRequiresConstructorAndDeclaredCapture(bool constructor, bool capture)
    {
        var property = Storage(OwnershipKind.Borrowed);
        var body = new StatementUsesFragments();
        var source = body.U.Written("value", ((ClassType)property.DeclaringType!).DisciplineSlot!, "borrowed");
        if(capture)
        {
            source.Parameter!.RetainedOwnership = OwnershipKind.Borrowed;
        }

        var assignment = StoreFragments.Assign(new PropertyReferenceExpression(Node(), property), UsesFragments.Ref(source));
        var block = Block(StatementUsesFragments.Run(assignment));
        var result = StatementUsesFragments.WalkWith(block, body.View(block, source) with { InConstructor = constructor });
        Assert.Empty(result.Uses);
        if(constructor && capture)
        {
            Assert.Empty(result.Rows);
        }
        else
        {
            Assert.Equal(RowReason.RetainedArrayLease, Assert.Single(result.Rows).Reason);
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    [InlineData(OwnershipKind.ReadonlyRef)]
    [InlineData(OwnershipKind.Owned)]
    public void FactorySelectsOnlyItsOwnProjectionAndAnUnambiguousLoan(OwnershipKind mode)
    {
        var type = Assert.IsType<ClassType>(Storage(mode).DeclaringType);
        var slot = type.DisciplineSlot!;
        var value = new Parameter("value", slot, ParameterModifier.ForQualification(mode));
        Assert.Same(slot, MethodBuilder.FactorySlot(type, new ConstructedType(type, [slot])));
        Assert.Null(MethodBuilder.FactorySlot(type, new ConstructedType(OwnedClass("Other<>"), [slot])));
        Assert.Null(MethodBuilder.FactorySlot(type, new ConstructedType(type, [Class("Other")])));
        Assert.Null(MethodBuilder.FactoryLender(slot, []));
        Assert.Null(MethodBuilder.FactoryLender(slot, [value, value]));
        Assert.Equal(mode == OwnershipKind.Owned ? null : 0, MethodBuilder.FactoryLender(slot, [value]));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    [InlineData(OwnershipKind.ReadonlyRef)]
    public void ALoanReadThroughThePropertyCannotConsumeTheReferent(OwnershipKind mode)
    {
        var property = Storage(mode);
        var body = new StatementUsesFragments();
        var u = body.U;
        var page = OwnedClass("Page");
        page.Modifiers = page.Modifiers with { Discipline = SubstructuralDiscipline.Linear };
        var box = u.Local("box", property.DeclaringType!);
        var read = new MemberAccessExpression(Node(), UsesFragments.Ref(box), property.Name, QualifiedType.Create(page, mode),
            member: new PropertyResult(property, box.Type, []));
        var drop = u.Method(page, "Drop", u.F.Void, ThisTier.Borrowed);
        var call = UsesFragments.Call(drop, read);
        var result = body.Walk(Block(StatementUsesFragments.Declare(box), StatementUsesFragments.Run(call)));
        Assert.Equal(UseAction.Move, Assert.Single(result.Uses).Use.Action);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void OwnedPropertyInitializationRequiresTheConstructedReceiver(bool constructor, bool onThis)
    {
        var property = Storage(OwnershipKind.Owned);
        var body = new StatementUsesFragments();
        var source = body.U.Written("value", property.Type, "owned");
        var box = body.U.Local("box", property.DeclaringType!);
        var target = onThis ? (Expression)new PropertyReferenceExpression(Node(), property)
            : new MemberAccessExpression(Node(), UsesFragments.Ref(box), property.Name, property.Type,
                member: new PropertyResult(property, box.Type, []));
        var assignment = StoreFragments.Assign(target, UsesFragments.Ref(source));
        var block = Block(StatementUsesFragments.Declare(box), StatementUsesFragments.Run(assignment));
        var result = StatementUsesFragments.WalkWith(block, body.View(block, source) with { InConstructor = constructor });
        if(constructor && onThis)
        {
            Assert.Empty(result.Rows);
        }
        else
        {
            Assert.Equal(RowReason.ProjectedPropertyOverwrite, Assert.Single(result.Rows).Reason);
        }
    }

    private static Property Storage(OwnershipKind mode, bool automatic = true)
    {
        var type = OwnedClass("Box<>");
        var slot = new TypeParameter("T", 0, type.Scope, type) { ProjectedOwnership = mode };
        slot.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        type.TypeParametersList.Add(slot);
        var property = new Property("Item", mode == OwnershipKind.Owned ? slot : QualifiedType.Create(slot, mode), default)
        {
            DeclaringType = type,
            Getter = new PropertyAccessor { IsAuto = automatic },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        type.PropertiesList.Add(property);
        return property;
    }
}