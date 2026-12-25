// How the C# releases a linear value its plan gives to something other than a block declaration.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ResourceTransferEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("struct")]
    [InlineData("ref-struct")]
    [InlineData("constructed-struct")]
    [InlineData("class")]
    public void AnAffineValueIsAutomaticallyDroppedOnlyInsideWith(string shape)
    {
        var type = f.DisciplinedValue(shape, SubstructuralDiscipline.Affine);
        var source = f.Local("source", type);
        var unscoped = Emitted(HandBuiltModel.Block(Declare(source, Fresh(type))));
        var scoped = Emitted(HandBuiltModel.Block(Declare(source, Fresh(type)), With(Ref(source), HandBuiltModel.Block())));

        Assert.DoesNotContain(".Drop()", unscoped, StringComparison.Ordinal);
        Assert.Equal(1, scoped.Split(".Drop()", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void AReassignedHolderReleasesItsFreshValueAndTheWithReleasesTheInstalledInstance()
    {
        var source = f.Local("source", f.DisciplinedValue("class", SubstructuralDiscipline.Linear));
        var scope = With(Ref(source), HandBuiltModel.Block(Run(Assign(source, Fresh(source.Type)))));
        var emitted = Emitted(HandBuiltModel.Block(Declare(source, Fresh(source.Type)), scope));

        Assert.Contains("MistOwnership.Handed(source, ref", emitted, StringComparison.Ordinal);
        Assert.Contains("MistOwnership.Taken(source =", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.Split(".Drop()", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void AParameterDroppedOnOneBranchIsReleasedUnderItsFlag()
    {
        var t = Owned("t", f.Token);

        Assert.Equal(
            """
            var __e1 = true;
            try
            {
                if (flag)
                {
                    MistOwnership.Handed(t, ref __e1).Drop();
                }
                Sink.Risky();
            }
            finally
            {
                if (__e1)
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            EmittedMethod(f.Function("Use", HandBuiltModel.Block(f.If(HandBuiltModel.Block(Run(DropOf(Ref(t))))), Run(f.Call(f.Risky))), t)));
    }

    [Fact]
    public void ALeaseParameterIsNotReleasedByItsCallee()
    {
        var t = Owned("t", f.Token, OwnershipKind.Frozen);

        Assert.Equal("Sink.Risky();", EmittedMethod(f.Function("Look", HandBuiltModel.Block(Run(f.Call(f.Risky))), t)));
    }

    [Fact]
    public void ADropReleasesWhatItsBodyLeftHeldInDeclarationOrder()
    {
        var drop = f.HolderDrop(HandBuiltModel.Block(f.If(HandBuiltModel.Block(Run(DropOf(Ref(f.Second)))))));

        Assert.Equal(
            """
            var __e1 = true;
            try
            {
                try
                {
                    if (flag)
                    {
                        MistOwnership.Handed(this.Second, ref __e1).Drop();
                    }
                }
                finally
                {
                    this.First.Drop();
                }
            }
            finally
            {
                if (__e1)
                {
                    this.Second.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            EmittedMethod(drop, f.Holder));
    }

    [Fact]
    public void ADeclaredDropReleasesFieldsAndAutomaticPropertiesTogetherInDeclarationOrder()
    {
        var keeper = Keeper();
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = keeper, Body = HandBuiltModel.Block(Run(f.Call(f.Risky))) };
        keeper.MethodsList.Add(drop);

        Assert.Equal(
            """
            try
            {
                try
                {
                    try
                    {
                        Sink.Risky();
                    }
                    finally
                    {
                        this.First?.Drop();
                    }
                }
                finally
                {
                    this.Second.Drop();
                }
            }
            finally
            {
                this.__Third_field.Drop();
            }
            """.ReplaceLineEndings("\n"),
            EmittedMethod(drop, keeper));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructCopyingAnInheritedDropReleasesWhatTheBaseCopyReleases(bool handsOnField)
    {
        var relevant = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var ancestor = HandBuiltModel.Struct("Ancestor");
        ancestor.Modifiers = relevant;
        var first = new Field("First", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = ancestor, DeclarationNode = HandBuiltModel.Node(1) };
        ancestor.FieldsList.Add(first);
        ancestor.PropertiesList.Add(new Property("Second", f.Shared, default)
        {
            DeclaringType = ancestor,
            DeclarationNode = HandBuiltModel.Node(2),
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        });
        var body = handsOnField
            ? HandBuiltModel.Block(Return(new FieldReferenceExpression(HandBuiltModel.Node(), first)))
            : HandBuiltModel.Block(Run(f.Call(f.Risky)));
        var drop = new Method("Drop", handsOnField ? f.Shared : f.Void, [], default) { DeclaringType = ancestor, Body = body };
        ancestor.MethodsList.Add(drop);
        var derived = HandBuiltModel.Struct("Derived");
        derived.Modifiers = relevant;
        derived.BaseType = ancestor;

        var copied = EmittedMethod(drop, derived);

        Assert.Equal(EmittedMethod(drop, ancestor), copied);
        Assert.Equal(handsOnField ? 0 : 1, copied.Split("this.First.Drop();").Length - 1);
        Assert.Equal(1, copied.Split("this.Second.Drop();").Length - 1);
    }

    [Fact]
    public void AFieldReleasedByTheDropBodyIsSkippedWhenALaterOperationThrows()
    {
        var drop = f.HolderDrop(HandBuiltModel.Block(
            f.If(HandBuiltModel.Block(Run(DropOf(Ref(f.First))))), Run(f.Call(f.Risky))));

        Assert.Equal(
            """
            var __e1 = true;
            try
            {
                try
                {
                    if (flag)
                    {
                        MistOwnership.Handed(this.First, ref __e1).Drop();
                    }
                    Sink.Risky();
                }
                finally
                {
                    if (__e1)
                    {
                        this.First.Drop();
                    }
                }
            }
            finally
            {
                this.Second.Drop();
            }
            """.ReplaceLineEndings("\n"),
            EmittedMethod(drop, f.Holder));
    }

    [Fact]
    public void AForInitializerIsReleasedOnceTheLoopIsLeft()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            {
                Token t = new Token(1);
                try
                {
                    for (; flag; )
                    {
                        Sink.Risky();
                        break;
                    }
                }
                finally
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(f.For(Declare(t, f.New(1)), HandBuiltModel.Block(Run(f.Call(f.Risky)), new BreakStatement())))));
    }

    [Fact]
    public void AWithReleasesTheInstalledInstanceNotTheHoldersCurrentValue()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            Token t = new Token(1);
            {
                var __e1 = t;
                MistContext.Push<Token>(__e1);
                try
                {
                    Sink.Risky();
                }
                finally
                {
                    MistContext.Pop<Token>();
                    __e1.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), With(Ref(t), HandBuiltModel.Block(Run(f.Call(f.Risky)))))));
    }

    [Fact]
    public void AWithOnOneBranchReleasesTheSavedInstanceAndTheHolderOwesOnTheOther()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            Token t = new Token(1);
            var __e1 = true;
            try
            {
                if (flag)
                {
                    {
                        var __e2 = MistOwnership.Handed(t, ref __e1);
                        MistContext.Push<Token>(__e2);
                        try
                        {
                        }
                        finally
                        {
                            MistContext.Pop<Token>();
                            __e2.Drop();
                        }
                    }
                }
            }
            finally
            {
                if (__e1)
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), f.If(HandBuiltModel.Block(With(Ref(t), HandBuiltModel.Block()))))));
    }

    [Fact]
    public void AWithOverAFieldLeavesItToItsContainer()
    {
        Assert.DoesNotContain(".Drop()", Emitted(HandBuiltModel.Block(With(Ref(f.First), HandBuiltModel.Block()))), StringComparison.Ordinal);
    }

    [Fact]
    public void AValueLentToAFrozenParameterIsReleasedOnceItsStatementIsDone()
    {
        Assert.Equal(
            """
            Token __e1 = default!;
            var __e2 = false;
            try
            {
                Sink.Peek(MistOwnership.Taken(__e1 = new Token(1), ref __e2));
            }
            finally
            {
                if (__e2)
                {
                    __e1.Drop();
                }
            }
            Sink.Risky();
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Run(f.Call(f.Peek, f.New(1))), Run(f.Call(f.Risky)))));
    }

    [Fact]
    public void AValueLentByALoopConditionIsReleasedEachIteration()
    {

        Assert.Equal(
            """
            Token __e1 = default!;
            var __e2 = false;
            try
            {
                while (Sink.Looks(MistOwnership.Taken(__e1 = new Token(1), ref __e2)))
                {
                    if (__e2)
                    {
                        __e2 = false;
                        __e1.Drop();
                    }
                    Sink.Risky();
                }
            }
            finally
            {
                if (__e2)
                {
                    __e1.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(new WhileStatement(Looks(f.New(1)), HandBuiltModel.Block(Run(f.Call(f.Risky)))))));
    }

    [Fact]
    public void AHandOffThroughAReferenceClearsTheFlagOnlyWhenTheReceiverIsThere()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            Token t = new Token(1);
            var __e1 = true;
            try
            {
                MistOwnership.Present(b, out var __e2).Use(MistOwnership.HandedTo(__e2, t, ref __e1));
            }
            finally
            {
                if (__e1)
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), Run(f.CallOn(Ref(new LocalVariable("b", f.Box)), conditional: false, Ref(t))))));
    }

    [Fact]
    public void AConditionalCallHandsOffOnlyWhenTheReceiverIsPresent()
    {
        var t = f.Local("t");
        var receiver = new LocalVariable("b", f.Box);

        Assert.Equal(
            """
            Token t = new Token(1);
            var __e1 = true;
            try
            {
                b?.Use(MistOwnership.Handed(t, ref __e1));
            }
            finally
            {
                if (__e1)
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), Run(f.CallOn(Ref(receiver), conditional: true, Ref(t))))));
    }

    [Fact]
    public void AHandOffWaitsForALaterArrayArgumentToFinish()
    {
        var t = f.Local("t");
        var arrayType = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [f.Int32]);
        var array = new ArrayLiteralExpression(HandBuiltModel.Node(), f.Int32, [f.Call(f.Risky)], arrayType);
        var pair = new Method("Pair", f.Void,
            [new Parameter("t", f.Token), new Parameter("items", arrayType)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };

        Assert.Equal(
            """
            Token t = new Token(1);
            var __e1 = true;
            try
            {
                Sink.Pair(t, MistOwnership.Handed<int[]>(new int[] { Sink.Risky() }, ref __e1));
            }
            finally
            {
                if (__e1)
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), Run(f.Call(pair, Ref(t), array)))));
    }

    [Fact]
    public void AThrowAfterCalleeEntryStillReleasesTheOwnedParameter()
    {
        var t = Owned("t", f.Token);

        Assert.Equal(
            """
            try
            {
                Sink.Risky();
            }
            finally
            {
                t.Drop();
            }
            """.ReplaceLineEndings("\n"),
            EmittedMethod(f.Function("Take", HandBuiltModel.Block(Run(f.Call(f.Risky))), t)));
    }

    [Fact]
    public void ARefStructDroppedOnOneBranchIsReleasedUnderItsFlag()
    {
        var lease = f.Local("l", f.Lease);
        var constructor = new Constructor("Lease", f.Lease, [new Parameter("id", f.Int32)], default) { DeclaringType = f.Lease };
        f.Lease.ConstructorsList.Add(constructor);
        var created = new NewExpression(HandBuiltModel.Node(), f.Lease, [HandBuiltModel.Literal(f.Int32, 8)], constructor, [], [f.Int32]);
        var block = HandBuiltModel.Block(Declare(lease, created), f.If(HandBuiltModel.Block(Run(DropOf(Ref(lease))))), Run(f.Call(f.Risky)));

        Assert.Equal(
            """
            Lease l = new Lease(8);
            var __e1 = true;
            try
            {
                if (flag)
                {
                    MistOwnership.Handed(l, ref __e1).Drop();
                }
                Sink.Risky();
            }
            finally
            {
                if (__e1)
                {
                    l.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(block));
    }

    [Fact]
    public void ADeconstructedFreshElementIsReleasedByItsTarget()
    {
        var a = f.Local("a");
        var n = f.Local("n", f.Int32);
        var emitted = Emitted(HandBuiltModel.Block(new TupleDeconstructionStatement([a, n], f.Tuple(f.New(1), HandBuiltModel.Literal(f.Int32, 2)))));

        Assert.EndsWith(
            """
            try
            {
            }
            finally
            {
                a.Drop();
            }
            """.ReplaceLineEndings("\n"),
            emitted,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheOwnershipHelpersCarryARefStructAndKeepTheFlagUnescaped()
    {
        var writer = new CSharpWriter();
        LifetimeLowering.Emit(writer);
        var helpers = writer.ToString();

        Assert.Contains("public static T Handed<T>(T value, scoped ref bool owned, bool enters = true) where T : allows ref struct", helpers, StringComparison.Ordinal);
        Assert.Contains("public static T Taken<T>(T value, scoped ref bool owned) where T : allows ref struct", helpers, StringComparison.Ordinal);
    }

    [Fact]
    public void AHandOffHelperClearsOwnershipOnlyWithAPresentReceiver()
    {
        var writer = new CSharpWriter();

        LifetimeLowering.Emit(writer);

        Assert.Contains(
            """
                public static T HandedTo<TReceiver, T>(TReceiver receiver, T value, scoped ref bool owned) where T : allows ref struct
                {
                    if (receiver is not null)
                    {
                        owned = false;
                    }
                    return value;
                }
            """.ReplaceLineEndings("\n"),
            writer.ToString().ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
    }

    private InvocationExpression Looks(Expression lent)
    {
        var looks = new Method("Looks", f.Boolean, [Owned("t", f.Token, OwnershipKind.Frozen)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return f.Call(looks, lent);
    }

    private ClassType Keeper()
    {
        var keeper = HandBuiltModel.Class("Keeper");
        keeper.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        keeper.FieldsList.Add(new Field("Second", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = keeper, DeclarationNode = HandBuiltModel.Node(2) });
        keeper.PropertiesList.AddRange(
        [
            property("First", f.Optional(f.Shared), 1, isAuto: true),
            property("Third", f.Shared, 3, isAuto: false),
            property("Count", f.Int32, 4, isAuto: true),
        ]);
        return keeper;

        Property property(string name, IMistType type, int offset, bool isAuto)
        {
            return new Property(name, type, default)
            {
                DeclaringType = keeper,
                DeclarationNode = HandBuiltModel.Node(offset),
                Getter = new PropertyAccessor { IsAuto = isAuto, Body = isAuto ? null : HandBuiltModel.Block() },
                Setter = new PropertyAccessor { IsAuto = true },
            };
        }
    }
}