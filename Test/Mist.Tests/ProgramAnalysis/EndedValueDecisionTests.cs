using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Which values an operator or an assignment ends with no holder of its own (ownership-v3 Requirements 8.5, 8.6, 19.1), how
/// each overwritten location guards its old value, and when an assignment's target goes stale (MIST0587).
/// </summary>
[Trait("Tier", "1")]
public sealed class EndedValueDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AScopeExitEndsALinearOrRelevantValueWithADropAndNothingElse()
    {
        Assert.True(EndedValues.EndsAtScopeExit(f.Token));
        Assert.True(EndedValues.EndsAtScopeExit(f.Shared));
        Assert.True(EndedValues.EndsAtScopeExit(f.TokenOrText));
        Assert.True(EndedValues.EndsAtScopeExit(Parameter(TypeParameterConstraintKind.Linear)));
        Assert.False(EndedValues.EndsAtScopeExit(f.Once));
        Assert.False(EndedValues.EndsAtScopeExit(f.Plain));
        Assert.False(EndedValues.EndsAtScopeExit(f.ValueTask));
        Assert.True(EndedValues.Ends(f.ValueTask));
    }

    [Fact]
    public void AnAssignmentEndsWhatAScopeExitWouldDropButNotAnAffineOrPlainValue()
    {
        Assert.True(EndedValues.EndsOnAssignment(f.Token));
        Assert.True(EndedValues.EndsOnAssignment(f.Optional(f.Token)));
        Assert.True(EndedValues.EndsOnAssignment(Parameter(TypeParameterConstraintKind.Linear)));
        Assert.True(EndedValues.EndsOnAssignment(Parameter(TypeParameterConstraintKind.Relevant)));
        Assert.True(EndedValues.EndsOnAssignment(f.Shared));
        Assert.False(EndedValues.EndsOnAssignment(f.Once));
        Assert.False(EndedValues.EndsOnAssignment(f.Plain));
    }

    [Theory]
    [InlineData("discarded", true)]
    [InlineData("lent to a frozen parameter", true)]
    [InlineData("read in place", true)]
    [InlineData("interpolated", true)]
    [InlineData("the receiver of a member that does not consume it", true)]
    [InlineData("a for-loop iterator", true)]
    [InlineData("declared", false)]
    [InlineData("assigned", false)]
    [InlineData("taken by an owned parameter", false)]
    [InlineData("dropped by its receiver", false)]
    [InlineData("returned", false)]
    public void AReplaceResultIsUnownedOnlyWhereNoOwnerTakesIt(string position, bool unowned)
    {
        var c = f.Local("c");
        var replace = Replace(Ref(c), f.New(7));
        var kept = f.Local("kept");
        var flag = f.Local("same", f.Boolean);
        var read = new Method("Read", f.Int32, [], default) { DeclaringType = f.Token };
        Statement statement = position switch
        {
            "discarded" => Run(replace),
            "lent to a frozen parameter" => Run(f.Call(f.Peek, replace)),
            "read in place" => Declare(flag, new BinaryExpression(HandBuiltModel.Node(), replace, BinaryOperatorKind.Equal, Ref(c), f.Boolean)),
            "interpolated" => Run(new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(replace)], f.Plain)),
            "the receiver of a member that does not consume it" => Run(new InvocationExpression(
                HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), replace, "Read", f.Int32), [], f.Int32, read, [])),
            "a for-loop iterator" => new ForStatement(null, null, replace, HandBuiltModel.Block()),
            "declared" => Declare(kept, replace),
            "assigned" => Run(Assign(kept, replace)),
            "taken by an owned parameter" => Run(f.Call(f.Take, replace)),
            "dropped by its receiver" => Run(DropOf(replace)),
            _ => Return(replace),
        };

        var parents = OwnershipAnalyzer.Parents(HandBuiltModel.Block(statement));

        Assert.Equal(unowned, EndedValues.Unowned(replace, parents));
        Assert.Equal(position == "a for-loop iterator", EndedValues.EndsInPlace(replace, parents));
    }

    [Fact]
    public void AReplaceOfADiscardedTaskEndsAtItsOwnStatementAndAnAffineOneEndsNothing()
    {
        var pending = f.Local("pending", f.ValueTask);
        var task = Replace(Ref(pending), f.Call(f.Producing(f.ValueTask)));
        var once = f.Local("once", f.Once);
        var affine = Replace(Ref(once), new NewExpression(HandBuiltModel.Node(), f.Once, [HandBuiltModel.Literal(f.Int32, 1)], f.Once.ConstructorsList[0], [], [f.Int32]));

        Assert.True(EndedValues.IsDiscardedTask(task));
        Assert.True(EndedValues.Unowned(task, OwnershipAnalyzer.Parents(HandBuiltModel.Block(Run(task)))));
        Assert.False(EndedValues.Unowned(affine, OwnershipAnalyzer.Parents(HandBuiltModel.Block(Run(affine)))));
    }

    [Fact]
    public void AnOverwrittenFieldOrLentSlotEndsItsOldValueUnlessItIsAHome()
    {
        var set = Instance("Set");
        var drop = f.HolderDrop(HandBuiltModel.Block());
        var constructor = new Constructor("Holder", f.Holder, [], default) { DeclaringType = f.Holder };
        var slot = Owned("s", f.Token, OwnershipKind.Borrowed);
        var lent = new Parameter("s", f.Token, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed));
        var bare = new Parameter("s", f.Shared, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted));
        var car = Owned("c", f.Holder, OwnershipKind.Borrowed);
        var tokens = f.Local("tokens", f.Plain);
        var element = new IndexExpression(HandBuiltModel.Node(), Ref(tokens), HandBuiltModel.Literal(f.Int32, 0), f.Token);
        var local = f.Local("t");

        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(Ref(f.First), set, _ => null));
        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(Ref(f.First), constructor, _ => null));
        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(Ref(lent), null, _ => null));
        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(Ref(bare), null, _ => null));
        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(Access(Ref(car), f.First), null, _ => null));
        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(element, null, _ => null));
        Assert.Null(EndedValues.Overwritten(Ref(f.First), drop, _ => null));
        Assert.Null(EndedValues.Overwritten(Ref(slot), null, _ => null));
        Assert.Null(EndedValues.Overwritten(Ref(local), null, _ => null));
    }

    [Fact]
    public void AUnionFieldEndsWhatItHoldsUnguardedSinceAnEmptyUnionHoldsNothingToEnd()
    {
        var either = new Field("Either", f.TokenOrText, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        var maybe = new Field("Maybe", f.Optional(f.Token), OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        var constructor = new Constructor("Holder", f.Holder, [], default) { DeclaringType = f.Holder };

        Assert.Equal(EndGuard.None, EndedValues.Overwritten(Ref(either), Instance("Set"), _ => null));
        Assert.Equal(EndGuard.None, EndedValues.Overwritten(Ref(either), constructor, _ => null));
        Assert.Equal(EndGuard.None, EndedValues.Overwritten(Ref(maybe), Instance("Set"), _ => null));
    }

    [Fact]
    public void ARefLocalIsTheLocationItAliases()
    {
        var alias = new LocalVariable("r", f.Token) { IsRef = true };

        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(Ref(alias), Instance("Set"), local => ReferenceEquals(local, alias) ? Ref(f.First) : null));
        Assert.Null(EndedValues.Overwritten(Ref(alias), Instance("Set"), local => ReferenceEquals(local, alias) ? Ref(f.Local("t")) : null));
    }

    [Fact]
    public void ARelevantFieldEndsItsOldValueOnAStoreAndOnATake()
    {
        var shared = new Field("Note", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        var other = f.Local("other", f.Optional(f.Shared));
        var take = new ReplaceExpression(HandBuiltModel.Node(), Ref(other), new DefaultExpression(HandBuiltModel.Node(), other.Type), other.Type, isTake: true);
        var maybe = new Field("Maybe", other.Type, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };

        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(Ref(shared), Instance("Set"), _ => null));
        Assert.Equal(EndGuard.None, EndedValues.Overwritten(Ref(maybe), Instance("Set"), _ => null, new AssignmentExpression(HandBuiltModel.Node(), Ref(maybe), take, maybe.Type)));
    }

    [Fact]
    public void AnOverwrittenTaskIsCompletedWithoutANullGuard()
    {
        var lent = new Parameter("t", f.ValueTask, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed));

        Assert.Equal(EndGuard.None, EndedValues.Overwritten(Ref(lent), null, _ => null));
    }

    [Fact]
    public void AStructFieldItsOwnConstructorHasNotAssignedEndsNothingWithoutAFlowToReadAStoreFrom()
    {
        var ticket = HandBuiltModel.Struct("Ticket");
        ticket.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        ticket.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = ticket });
        ticket.ConstructorsList.Add(new Constructor("Ticket", ticket, [new Parameter("id", f.Int32)], default) { DeclaringType = ticket });
        var held = new Field("Held", ticket, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(held);
        var made = new NewExpression(HandBuiltModel.Node(), ticket, [], null, [], []);
        var once = new Constructor("Holder", f.Holder, [], default) { DeclaringType = f.Holder, Body = HandBuiltModel.Block(Run(Store(held, made))) };
        var chained = new Constructor("Holder", f.Holder, [], default) { DeclaringType = f.Holder, ChainKind = ConstructorChainKind.This, Body = HandBuiltModel.Block(Run(Store(held, made))) };

        Assert.Null(EndedValues.Overwritten(Ref(held), once, _ => null));
        Assert.Equal(EndGuard.None, EndedValues.Overwritten(Ref(held), chained, _ => null));
        Assert.Equal(EndGuard.None, EndedValues.Overwritten(Ref(held), Instance("Set"), _ => null));
    }

    [Fact]
    public void AnInitializerEntryEndsWhatTheConstructorStoredInALinearField()
    {
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "First", f.New(5), f.Token, member: new FieldResult(f.First, f.Holder, []));
        var creation = new NewExpression(HandBuiltModel.Node(), f.Holder, [], null, [entry], []);

        Assert.Equal(EndGuard.Null, EndedValues.Entry(creation, entry));
    }

    [Fact]
    public void AStoreThroughAnAutomaticSetterOrIntoABackingFieldEndsTheOldValueOnce()
    {
        var automatic = Note("Auto", new PropertyAccessor { IsAuto = true });
        var written = Note("Written", new PropertyAccessor { Body = HandBuiltModel.Block() });
        var car = Owned("c", f.Holder, OwnershipKind.Borrowed);
        var through = new MemberAccessExpression(HandBuiltModel.Node(), Ref(car), "Auto", f.Shared, member: new PropertyResult(automatic, f.Holder, []));
        var setter = new MemberAccessExpression(HandBuiltModel.Node(), Ref(car), "Written", f.Shared, member: new PropertyResult(written, f.Holder, []));
        var store = new AssignmentExpression(HandBuiltModel.Node(), through, f.New(2), f.Shared);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Auto", f.New(5), f.Shared, member: new PropertyResult(automatic, f.Holder, []));

        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(through, null, _ => null));
        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(new PropertyReferenceExpression(HandBuiltModel.Node(), automatic), Instance("Set"), _ => null));
        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(new BackingFieldReferenceExpression(HandBuiltModel.Node(), written), null, _ => null));
        Assert.Null(EndedValues.Overwritten(setter, null, _ => null));
        Assert.True(EndedValues.EndsProperty(store, null));
        Assert.Equal(EndGuard.Null, EndedValues.Entry(new NewExpression(HandBuiltModel.Node(), f.Holder, [], null, [entry], []), entry));
    }

    [Theory]
    [InlineData("a member writing the holder", true)]
    [InlineData("an exchange of the holder", true)]
    [InlineData("an object borrow of this", true)]
    [InlineData("a member writing below the holder", false)]
    [InlineData("an exchange of the target itself", false)]
    [InlineData("an object borrow of the holder", false)]
    public void ATargetGoesStaleWhenTheValueReplacesAnOwnedValueItIsReachedThrough(string writer, bool stale)
    {
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Token };
        f.Token.FieldsList.Add(id);
        var holder = Access(This(), f.First);
        var target = Access(holder, id);
        WrittenPath write = writer switch
        {
            "a member writing the holder" => new(null, f.First, Inclusive: true, "'Refresh'"),
            "a member writing below the holder" => new(null, f.First, Inclusive: false, "'Tick'"),
            "an exchange of the holder" => new(Access(This(), f.First), null, Inclusive: true, "the exchange"),
            "an object borrow of this" => new(This(), null, Inclusive: false, "the call"),
            "an exchange of the target itself" => new(Access(Access(This(), f.First), id), null, Inclusive: true, "the exchange"),
            _ => new(Access(This(), f.First), null, Inclusive: false, "the call"),
        };

        var found = ExchangeDecision.Stale(target, [write]);

        Assert.Equal(stale, found is not null);
        if(found is var (read, _))
        {
            Assert.Same(holder, read);
        }
    }

    [Fact]
    public void ATargetReachedThroughARefLocalGoesStaleWhenTheLocationItNamesIsReplaced()
    {
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Token };
        var alias = new LocalVariable("a", f.Token) { IsRef = true };
        var holder = Access(This(), f.First);

        var found = ExchangeDecision.Stale(Access(Ref(alias), id), [new WrittenPath(null, f.First, Inclusive: true, "'Refresh'")], local => ReferenceEquals(local, alias) ? holder : null);

        Assert.Same(holder, Assert.NotNull(found).Read);
    }

    [Fact]
    public void ATargetReachedOnlyThroughOrdinaryValuesNeverGoesStale()
    {
        var plain = f.Local("p", f.Plain);
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Plain };

        Assert.Null(ExchangeDecision.Stale(Access(Ref(plain), id), [new WrittenPath(Ref(plain), null, Inclusive: true, "the exchange")]));
    }

    private static ReplaceExpression Replace(Expression slot, Expression value)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), slot, value, slot.Type);
    }

    private ThisExpression This()
    {
        return new ThisExpression(HandBuiltModel.Node(), f.Holder);
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private Method Instance(string name)
    {
        return new Method(name, f.Void, [], default) { DeclaringType = f.Holder, Body = HandBuiltModel.Block() };
    }

    private Property Note(string name, PropertyAccessor setter)
    {
        var property = new Property(name, f.Shared, default) { DeclaringType = f.Holder, Getter = new PropertyAccessor { IsAuto = setter.IsAuto }, Setter = setter };
        f.Holder.PropertiesList.Add(property);
        return property;
    }

    private static TypeParameter Parameter(TypeParameterConstraintKind kind)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new KeywordConstraint(kind));
        return parameter;
    }
}