// Which bindings and fields a release reaches, decided one function at a time over types built by
// hand. How a linear local's release follows the executed path is LocalLifetimeTests' and how it is
// written is LocalLifetimeEmissionTests'; these are the decisions both stand on.

using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class DropInsertionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void OnlyLinearAndRelevantBindingsAreReleasedAtScopeExit()
    {
        Assert.Equal(
            [LifetimeRelease.AtExit, LifetimeRelease.AtExit, LifetimeRelease.None, LifetimeRelease.None],
            new[] { f.Token, f.Shared, f.Once, f.Plain }.Select(type => Unplanned(f.Local("x", type))));
    }

    [Fact]
    public void ACoveredLinearLocalFollowsItsPlan()
    {
        var t = f.Local("t");
        var declaration = Declare(t, f.New(1));
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement> { [t] = declaration });

        Assert.Equal(LifetimeRelease.None, DropInsertion.ReleaseOf(declaration, [], plan));

        plan.Owe(t);
        Assert.Equal(LifetimeRelease.AtExit, DropInsertion.ReleaseOf(declaration, [], plan));

        plan.Mark(Ref(t), t, owned: false);
        Assert.Equal(LifetimeRelease.Guarded, DropInsertion.ReleaseOf(declaration, [], plan));
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Relevant, false, "None", "None")]
    [InlineData(SubstructuralDiscipline.Relevant, true, "AtExit", "AtExit")]
    [InlineData(SubstructuralDiscipline.Linear, false, "None", "None")]
    [InlineData(SubstructuralDiscipline.Linear, true, "None", "None")]
    public void AStoredBorrowHasNoReleaseAndAFreshValueHasOneOwner(
        SubstructuralDiscipline discipline, bool fresh, string inBlock, string asLoopInitializer)
    {
        var type = HandBuiltModel.OwnedStruct("Gauge");
        type.Modifiers = type.Modifiers with { Discipline = discipline };
        type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });
        var lease = new LocalVariable("lease", type) { InfersOwnership = true };
        Expression value = fresh ? new NewExpression(HandBuiltModel.Node(), type, [], null, [], []) : Ref(new LocalVariable("lender", type));
        var declaration = Declare(lease, value);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement> { [lease] = declaration })
        {
            Tiers = new LocalTiers(asked => ReferenceEquals(asked, lease) ? Holder.Borrowed : null, _ => null),
        };

        Assert.Equal(Enum.Parse<LifetimeRelease>(inBlock), DropInsertion.ReleaseOf(declaration, [], plan));
        Assert.Equal(Enum.Parse<LifetimeRelease>(asLoopInitializer), DropInsertion.ReleaseOf(declaration, plan));
    }

    [Fact]
    public void ARelevantLocalKeepsTheSubtreeApproximation()
    {
        var s = f.Local("s", f.Shared);
        var alias = f.Local("alias", f.Shared);
        var take = new Method("Keep", f.Void, [new Parameter("s", f.Shared)], new MemberModifiers { IsStatic = true });

        Assert.Equal(LifetimeRelease.AtExit, DropInsertion.ReleaseOf(Declare(s, f.New(1, f.Shared)), [Declare(alias, Ref(s))], LifetimePlan.Empty));
        Assert.Equal(LifetimeRelease.None, DropInsertion.ReleaseOf(Declare(s, f.New(1, f.Shared)), [Run(f.Call(take, Ref(s)))], LifetimePlan.Empty));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AStorageAliasHasNoScopeReleaseAndAValueCopyDoes(bool byRef, bool readOnly)
    {
        var type = HandBuiltModel.OwnedStruct("Gauge");
        type.Modifiers = type.Modifiers with { Discipline = SubstructuralDiscipline.Relevant };
        type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });
        var slot = new Field("Slot", type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true });
        var local = new LocalVariable("item", type) { IsRef = byRef, IsReadonly = readOnly };
        var declaration = Declare(local, new FieldReferenceExpression(HandBuiltModel.Node(), slot));

        var expected = byRef ? LifetimeRelease.None : LifetimeRelease.AtExit;
        Assert.Equal(expected, DropInsertion.ReleaseOf(declaration, [], LifetimePlan.Empty));
    }

    [Fact]
    public void APlanReleasesNothingItDoesNotCover()
    {
        var t = f.Local("t");

        Assert.False(LifetimePlan.Empty.Covers(Declare(t, f.New(1))));
        Assert.Equal(LifetimeRelease.None, LifetimePlan.Empty.ReleaseOf(Declare(t, f.New(1))));
    }

    [Fact]
    public void MarksAreReadOnlyForAGuardedLocal()
    {
        var t = f.Local("t");
        var u = f.Local("u");
        var at = Ref(t);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>
        {
            [t] = Declare(t, f.New(1)),
            [u] = Declare(u, f.New(2)),
        });

        plan.Owe(t);
        plan.Mark(at, t, owned: false);
        plan.Mark(at, u, owned: false);

        Assert.Equal([new LifetimeMark(t, Owned: false)], plan.MarksAfter(at));
    }

    [Fact]
    public void AnUninitializedLocalIsAcquiredWhereItIsFirstAssigned()
    {
        var r = f.Local("r");
        var declaration = Declare(r, null);
        var assignment = Assign(r, f.New(1));
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement> { [r] = declaration });

        Assert.Null(plan.AcquiredAt(declaration));

        plan.Mark(assignment, r, owned: true);
        Assert.Same(assignment.Node, plan.AcquiredAt(declaration));
    }

    [Fact]
    public void ADropReturningADroppableValueChains()
    {
        Assert.Equal("(b.Drop()).Drop()", DropInsertion.DropChain("b", Box()));
    }

    [Theory]
    [InlineData("class", "(d.Drop()).Drop()")]
    [InlineData("struct", "(d.Drop()).Drop()")]
    [InlineData("grandchild", "(d.Drop()).Drop()")]
    [InlineData("closed base", "(d.Drop()).Drop()")]
    [InlineData("undroppable result", "d.Drop()")]
    [InlineData("synthesized below", "d.Drop()")]
    public void TheValueAnInheritedDropReturnsIsDroppedToo(string shape, string expected)
    {
        ConcreteType parent = shape == "struct" ? HandBuiltModel.Struct("Parent") : HandBuiltModel.Class("Parent");
        ConcreteType derived = shape == "struct" ? HandBuiltModel.Struct("Derived") : HandBuiltModel.Class("Derived");
        parent.Modifiers = derived.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var element = new TypeParameter("T", 0, new Scope(null), parent);
        parent.MethodsList.Add(new Method("Drop", shape switch { "closed base" => element, "undroppable result" => f.Int32, _ => f.Token }, [], default) { DeclaringType = parent });
        derived.BaseType = parent;
        if(shape == "closed base")
        {
            parent.TypeParametersList.Add(element);
            derived.BaseType = new ConstructedType(parent, [f.Token]);
        }
        else if(shape == "synthesized below")
        {
            derived.FieldsList.Add(new Field("Held", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = derived });
        }
        else if(shape == "grandchild")
        {
            var middle = derived;
            derived = HandBuiltModel.Class("Grandchild");
            derived.Modifiers = middle.Modifiers;
            derived.BaseType = middle;
        }

        Assert.Equal(expected, DropInsertion.DropChain("d", derived));
    }

    [Fact]
    public void AContainerWithDroppableFieldsGetsASynthesizedDropInDeclarationOrder()
    {
        var pair = Container("Pair", "First", "Second");

        Assert.True(DropInsertion.SynthesizesDrop(pair));
        Assert.Equal(
            ["this.First.Drop();", "this.Second.Drop();"],
            DropInsertion.DroppableFields(pair).Select(DropInsertion.FieldDrop));
    }

    [Fact]
    public void ADeclaredDropOwesEveryFieldItDoesNotHandBack()
    {
        var logged = Container("Logged", "Inner");
        var box = Box();
        var silent = new Method("Drop", f.Void, [], default) { Body = HandBuiltModel.Block() };
        var handing = box.MethodsList.Single(method => method.Name == "Drop");

        Assert.False(DropInsertion.SynthesizesDrop(box));
        Assert.Equal(["Inner"], DropInsertion.StorageOwedBy(silent, logged).Select(slot => slot.Name));
        Assert.Empty(DropInsertion.StorageOwedBy(handing, box));
    }

    [Theory]
    [InlineData("Drop", "relevant", "never", true)]
    [InlineData("Drop", "relevant", "always", false)]
    [InlineData("Drop", "relevant", "on one branch", true)]
    [InlineData("Drop", "not droppable", "never", false)]
    [InlineData("Drop", "linear", "on one branch", true)]
    [InlineData("Drop", "linear type parameter", "on one branch", true)]
    [InlineData("Close", "relevant", "never", false)]
    public void ADeclaredDropOwesEveryAutomaticPropertyItDoesNotHandOnAlongEveryPath(string method, string stored, string shape, bool owed)
    {
        var keeper = HandBuiltModel.Class("Keeper");
        keeper.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var item = new TypeParameter("T", 0, keeper.Scope, keeper);
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        keeper.TypeParametersList.Add(item);
        MistType type = stored switch
        {
            "relevant" => f.Shared,
            "linear" => f.Token,
            "linear type parameter" => item,
            _ => f.Int32,
        };
        var note = new Property("Note", type, default)
        {
            DeclaringType = keeper,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        keeper.PropertiesList.Add(note);
        var handOn = Return(new PropertyReferenceExpression(HandBuiltModel.Node(), note));
        var body = shape switch
        {
            "always" => HandBuiltModel.Block(handOn),
            "on one branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(handOn))),
            _ => HandBuiltModel.Block(),
        };
        var drop = new Method(method, f.Void, [], default) { DeclaringType = keeper, Body = body };

        Assert.Equal(owed ? ["Note"] : [], DropInsertion.StorageOwedBy(drop, keeper).Select(slot => slot.Name));
    }

    [Fact]
    public void AStructCopyingAnInheritedDropOwnsTheFlattenedStorage()
    {
        var root = HandBuiltModel.Struct("Root");
        var middle = HandBuiltModel.Struct("Middle");
        middle.BaseType = root;
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.BaseType = middle;
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = root, Body = HandBuiltModel.Block() };
        var other = new Method("Close", f.Void, [], default) { DeclaringType = root, Body = HandBuiltModel.Block() };
        root.MethodsList.AddRange([drop, other]);

        Assert.Same(root, DropInsertion.StorageOwner(drop, root));
        Assert.Same(middle, DropInsertion.StorageOwner(drop, middle));
        Assert.Same(leaf, DropInsertion.StorageOwner(drop, leaf));
        Assert.Null(DropInsertion.StorageOwner(other, leaf));
        Assert.Null(DropInsertion.StorageOwner(drop, HandBuiltModel.Struct("Unrelated")));
    }

    [Fact]
    public void ADeclaredDropReleasesStillHeldStorageAcrossTheFlattenedLayout()
    {
        var root = HandBuiltModel.Struct("Root");
        var middle = HandBuiltModel.Struct("Middle");
        middle.BaseType = root;
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.BaseType = middle;
        var moved = new Field("Moved", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = root };
        root.FieldsList.AddRange([moved, new Field("Kept", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = root }]);
        root.PropertiesList.Add(new Property("Note", f.Shared, default)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { IsAuto = true },
        });
        middle.FieldsList.Add(new Field("Local", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = middle });
        leaf.FieldsList.Add(new Field("Extra", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = leaf });
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = middle, Body = HandBuiltModel.Block() };
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Cover(moved);

        Assert.Equal(["Kept", "Note", "Local"], DropInsertion.ReleasedStorage(drop, middle, plan).Select(item => item.Slot.Name));
        Assert.Equal(["Kept", "Note", "Local", "Extra"], DropInsertion.ReleasedStorage(drop, leaf, plan).Select(item => item.Slot.Name));
    }

    [Theory]
    [InlineData("relevant", "automatic", false)]
    [InlineData("relevant", "field", false)]
    [InlineData("relevant", "arrow to field", false)]
    [InlineData("relevant", "another value", true)]
    [InlineData("relevant", "arrow to another value", true)]
    [InlineData("relevant", "another value or field", true)]
    [InlineData("affine", "field", false)]
    [InlineData("affine", "another value", true)]
    [InlineData("affine", "another value or field", false)]
    public void HandingOnWhatAGetterReturnsEndsOnlyTheStorageItReads(string stored, string getter, bool owed)
    {
        var type = stored == "relevant" ? f.Shared : f.Once;
        var keeper = HandBuiltModel.Class("Keeper");
        var hasBody = getter != "automatic" && !getter.StartsWith("arrow", StringComparison.Ordinal);
        var body = HandBuiltModel.Block();
        var note = new Property("Note", type, default)
        {
            DeclaringType = keeper,
            Getter = new PropertyAccessor { IsAuto = getter == "automatic", Body = hasBody ? body : null },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        var field = new BackingFieldReferenceExpression(HandBuiltModel.Node(), note);
        note.Getter.ExpressionBody = getter switch
        {
            "arrow to field" => field,
            "arrow to another value" => f.New(1, type),
            _ => null,
        };
        body.Statements = getter switch
        {
            "field" => [Return(field)],
            "another value or field" => [f.If(HandBuiltModel.Block(Return(f.New(1, type)))), Return(field)],
            _ => [Return(f.New(1, type))],
        };
        keeper.PropertiesList.Add(note);
        var drop = new Method("Drop", f.Void, [], default)
        {
            DeclaringType = keeper,
            Body = HandBuiltModel.Block(Return(new PropertyReferenceExpression(HandBuiltModel.Node(), note))),
        };

        Assert.Equal(owed ? ["Note"] : [], DropInsertion.StorageOwedBy(drop, keeper).Select(slot => slot.Name));
    }

    /// <summary>
    /// A hand-off is recognised by the binding it reaches, not by a local that shares its name.
    /// </summary>
    [Fact]
    public void AParameterIsReleasedAsItsPlanSaysOrElseAsItsBodyReads()
    {
        var keep = new Method("Keep", f.Void, [new Parameter("s", f.Shared)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var linear = new Parameter("t", f.Token);
        var kept = new Parameter("s", f.Shared);
        var passed = new Parameter("p", f.Shared);
        var namesake = f.Local("s", f.Shared);
        var method = f.Function("Use", HandBuiltModel.Block(Run(f.Call(keep, Ref(passed))), Run(f.Call(keep, Ref(namesake)))), linear, kept, passed);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.Cover(linear);
        plan.Owe(linear);
        plan.Mark(Ref(linear), linear, owned: false);

        Assert.Equal(
            [(linear, LifetimeRelease.Guarded), (kept, LifetimeRelease.AtExit)],
            DropInsertion.ReleasedParameters(method, method.Body!, plan));
    }

    [Fact]
    public void AFieldIsReleasedAsItsPlanSaysOrElseAsItsDropReads()
    {
        var shared = new Field("Log", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(shared);
        var drop = f.HolderDrop(HandBuiltModel.Block(Run(DropOf(Ref(f.First)))));
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.Cover(f.First);
        plan.Cover(f.Second);
        plan.Owe(f.Second);

        Assert.Equal(
            [(f.Second, LifetimeRelease.AtExit), (shared, LifetimeRelease.AtExit)],
            DropInsertion.ReleasedFields(drop, f.Holder, plan));
    }

    /// <summary>
    /// A disposable CLR field joins no synthetic cascade, so the three readers of one body agree the
    /// holder owes nothing: none is synthesized to lower, none planned to track, and none judged to run.
    /// </summary>
    [Fact]
    public void ALinearHolderOfOnlyAnInheritedDisposableFieldDropsNothing()
    {
        var resource = HandBuiltModel.Class("Resource");
        resource.HasDrop = true;
        resource.IsDisposableDrop = true;
        resource.BaseType = new ClassType("Base", "Probe", null, null, null) { HasDrop = true, IsDisposableDrop = true };
        resource.MethodsList.Add(new Method("Dispose", f.Void, [], default) { DeclaringType = resource });
        var holder = HandBuiltModel.Class("Holder");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        holder.FieldsList.Add(new Field("Resource", resource, OwnershipKind.Unrestricted, default) { DeclaringType = holder });

        Assert.False(DropInsertion.SynthesizesDrop(holder));
        Assert.Empty(PurityJudge.Drops(holder, awaitable: false));
        Assert.False(LocalLifetimes.IsTracked(holder));
    }

    private static LifetimeRelease Unplanned(LocalVariable local)
    {
        var definition = (ClassType)local.Type;
        var made = new NewExpression(HandBuiltModel.Node(), definition, [], definition.ConstructorsList[0], [], []);

        return DropInsertion.ReleaseOf(Declare(local, made), [], LifetimePlan.Empty);
    }

    private ClassType Container(string name, params string[] fields)
    {
        var container = HandBuiltModel.Class(name);
        container.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };

        foreach(var field in fields)
        {
            container.FieldsList.Add(new Field(field, f.Token, default, default) { DeclaringType = container });
        }

        return container;
    }

    private ClassType Box()
    {
        var box = Container("Box", "Inner");
        var inner = box.FieldsList[0];
        box.MethodsList.Add(new Method("Drop", f.Token, [], default)
        {
            DeclaringType = box,
            Body = HandBuiltModel.Block(Return(new FieldReferenceExpression(HandBuiltModel.Node(), inner))),
        });

        return box;
    }
}