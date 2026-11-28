using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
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

/// <summary>
/// The C# the backend writes where ownership-v3 Requirement 7.1 holds a value by location: a context value of a
/// struct that is not copyable, read, reinstalled and released in the box the context holds it in, and a ref struct local in
/// Mist-async code, released at the end of a scope that reaches no await. Both programs print the same whether or not a copy is
/// taken until something changes the value, so the emitted text is what is asserted.
/// </summary>
public sealed class InstalledLocationEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "var g = MistContext.Peek<Grip>();", "Sink.Look(System.Runtime.CompilerServices.Unsafe.Unbox<Grip>(g));")]
    [InlineData(false, "var g = (Grip)MistContext.Peek<Grip>();", "Sink.Look(g);")]
    public void AContextClauseOfALinearStructReadsTheInstalledValueInPlace(bool linear, string peek, string read)
    {
        var grip = Struct("Grip", linear);
        var g = new LocalVariable("g", grip) { IsContextBound = true };
        var look = new Method("Look", f.Void, [new Parameter("g", grip)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var reader = new Method("Read", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block(Run(f.Call(look, Ref(g)))) };
        reader.ContextBindingsList.Add(new ContextBinding(grip, "g"));

        var emitted = EmittedMethod(reader);

        Assert.Contains(peek, emitted, StringComparison.Ordinal);
        Assert.Contains(read, emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("linear", "object __e1 = new Grip(1);", true)]
    [InlineData("dropping owned", "object __e1 = new Grip(1);", true)]
    [InlineData("copyable owned", "var __e1 = new Grip(1);", false)]
    public void AWithInstallsAStructThatIsNotCopyableItIsGivenAndReleasesTheValueItInstalled(string kind, string installed, bool boxed)
    {
        var grip = Struct("Grip", kind == "linear", dropped: kind != "copyable owned");
        var emitted = Emitted(HandBuiltModel.Block(With(f.New(1, grip), HandBuiltModel.Block())));

        Assert.Contains(installed, emitted, StringComparison.Ordinal);
        Assert.Contains("MistContext.Push<Grip>(__e1);", emitted, StringComparison.Ordinal);
        Assert.Equal(boxed, emitted.Contains("System.Runtime.CompilerServices.Unsafe.Unbox<Grip>(__e1).Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("affine", "object p = new Pack(1);")]
    [InlineData("dropping owned", "object p = new Pack(1);")]
    [InlineData("copyable owned", "var p = new Pack(1);")]
    public void ANamedWithBindingOfAnAffineOrDroppingOwnedStructIsReleasedInTheBoxItInstalled(string kind, string installed)
    {
        var pack = HandBuiltModel.Struct("Pack");
        pack.Modifiers = new MemberModifiers { IsOwned = kind != "affine", Discipline = kind == "affine" ? SubstructuralDiscipline.Affine : SubstructuralDiscipline.None };
        if(kind != "copyable owned")
        {
            pack.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = pack });
        }

        pack.ConstructorsList.Add(new Constructor("Pack", pack, [new Parameter("id", f.Int32)], default) { DeclaringType = pack });
        var p = new LocalVariable("p", pack) { IsContextBound = true };

        var emitted = Emitted(HandBuiltModel.Block(With(f.New(1, pack), HandBuiltModel.Block(), p)));

        Assert.Contains(installed, emitted, StringComparison.Ordinal);
        Assert.Equal(kind != "copyable owned", emitted.Contains("System.Runtime.CompilerServices.Unsafe.Unbox<Pack>(p).Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "object __e1 = g;")]
    [InlineData(false, "var __e1 = g;")]
    public void AWithReinstallingALinearContextBindingPushesTheBoxItHolds(bool linear, string installed)
    {
        var grip = Struct("Grip", linear, dropped: linear);
        var g = new LocalVariable("g", grip) { IsContextBound = true };
        var reader = new Method("Again", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block(With(Ref(g), HandBuiltModel.Block())) };
        reader.ContextBindingsList.Add(new ContextBinding(grip, "g"));

        var emitted = EmittedMethod(reader);

        Assert.Contains(installed, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(".Drop();", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefStructLocalInAsyncCodeIsReleasedAtTheEndOfTheBlockThatEndsBeforeTheAwait()
    {
        var lease = Lease();
        var l = f.Local("l", lease);
        var look = Looking(lease);

        var emitted = EmittedAsync(HandBuiltModel.Block(Declare(l, f.New(1, lease)), Run(f.Call(look, Ref(l))), Run(f.Call(f.Risky))), Run(Awaited(f.Call(f.Producing(f.Task)))));

        var released = emitted.IndexOf("l.Drop();", StringComparison.Ordinal);
        Assert.InRange(released, emitted.IndexOf("Sink.Risky()", StringComparison.Ordinal) + 1, emitted.IndexOf("await ", StringComparison.Ordinal));
        Assert.DoesNotContain("GetAwaiter().GetResult()", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ALinearStructLocalThatIsNoRefStructIsReleasedInAsyncCodeAtTheEndOfItsScopeAfterTheAwait()
    {
        var grip = Struct("Grip", linear: true, dropped: true);
        var l = f.Local("l", grip);
        var look = Looking(grip);

        var emitted = EmittedAsync(Declare(l, f.New(1, grip)), Run(f.Call(look, Ref(l))), Run(Awaited(f.Call(f.Producing(f.Task)))), Run(f.Call(f.Risky)));

        Assert.True(emitted.IndexOf("await ", StringComparison.Ordinal) < emitted.IndexOf("l.Drop();", StringComparison.Ordinal));
        Assert.True(emitted.IndexOf("Sink.Risky()", StringComparison.Ordinal) < emitted.IndexOf("l.Drop();", StringComparison.Ordinal));
        Assert.DoesNotContain("GetAwaiter().GetResult()", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "var c = MistContext.Peek", "Sink.Look(MistCells.Located<T>(ref c));")]
    [InlineData(true, "var c = (T)MistContext.Peek", "Sink.Look(c);")]
    public void AContextClauseOfAnOwnedTypeParameterThatMayBeAStructReadsTheInstalledValueInPlace(bool classConstrained, string peek, string read)
    {
        var t = new TypeParameter("T", 0, new Scope(null), declaringType: null);
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        if(classConstrained)
        {
            t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        }

        var c = new LocalVariable("c", t) { IsContextBound = true };
        var look = new Method("Look", f.Void, [new Parameter("c", t)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var reader = new Method("Read", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block(Run(f.Call(look, Ref(c)))) };
        t.DeclaringMethod = reader;
        reader.TypeParametersList.Add(t);
        reader.ContextBindingsList.Add(new ContextBinding(t, "c"));

        var emitted = EmittedMethod(reader);

        Assert.Contains(peek, emitted, StringComparison.Ordinal);
        Assert.Contains(read, emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefStructLocalInAsyncCodeCompletesInPlaceOnlyACallTheBackendPromoted()
    {
        var lease = Lease();
        var l = f.Local("l", lease);
        var look = Looking(lease);
        var tick = new Method("Tick", f.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block() };
        f.Model.Model.TaskDrops.RecordDrop(tick);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        var emitted = EmittedAsync(HandBuiltModel.Block(Declare(l, f.New(1, lease)), Run(f.Call(tick)), Run(f.Call(look, Ref(l)))), Run(Awaited(f.Call(f.Producing(f.Task)))));

        Assert.Contains("Sink.Tick().GetAwaiter().GetResult();", emitted, StringComparison.Ordinal);
        Assert.Contains("await Sink.", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.Split("GetAwaiter().GetResult()").Length);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefStructLocalInCodeSynchronousInMistIsReleasedAtTheEndOfItsScope()
    {
        var lease = Lease();
        var l = f.Local("l", lease);
        var look = Looking(lease);

        var emitted = Emitted(HandBuiltModel.Block(Declare(l, f.New(1, lease)), Run(f.Call(look, Ref(l))), Run(f.Call(f.Producing(f.Task))), Run(f.Call(f.Risky))));

        Assert.DoesNotContain("await ", emitted, StringComparison.Ordinal);
        Assert.True(emitted.IndexOf("Sink.Risky()", StringComparison.Ordinal) < emitted.IndexOf("l.Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "var c = MistContext.Peek<Car>();", "System.Runtime.CompilerServices.Unsafe.Unbox<Car>(c).E = ")]
    [InlineData(false, "var c = (Car)MistContext.Peek<Car>();", "c.E = ")]
    public void AContextClauseOfAnOwnedStructThatIsNotCopyableChangesTheInstalledValueInPlace(bool holdsOwned, string peek, string write)
    {
        var car = new StructType("Car", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
        var engine = holdsOwned ? (IMistType)Changeable(OwnedSlotFragments.Class("Engine", new MemberModifiers { IsOwned = true })) : f.Int32;
        var field = new Field("E", engine, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = car };
        car.FieldsList.Add(field);
        var c = new LocalVariable("c", car) { IsContextBound = true };
        var value = holdsOwned ? (Expression)new NewExpression(HandBuiltModel.Node(), engine, [], constructor: null, initializer: [], parameterTypes: null) : HandBuiltModel.Literal(f.Int32, 2);
        var store = new AssignmentExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(c), "E", engine, member: new FieldResult(field, car, [])), value, engine);
        var renew = new Method("Renew", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block(Run(store)) };
        renew.ContextBindingsList.Add(new ContextBinding(car, "c"));

        var emitted = EmittedMethod(renew);

        Assert.Contains(peek, emitted, StringComparison.Ordinal);
        Assert.Contains(write, emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AReplaceTakesItsSlotScopedSoItsResultOutlivesTheSlot()
    {
        var writer = new Backends.CSharpTranspiler.Emitter.CSharpWriter();
        ExchangeLowering.Emit(writer);

        Assert.Contains("public static T Replace<T>(T value, scoped ref T slot) where T : allows ref struct", writer.ToString(), StringComparison.Ordinal);
    }

    private static string EmittedAsync(params Statement[] statements)
    {
        var run = new Method("Run", HandBuiltModel.Struct("Void"), [], new MemberModifiers { IsStatic = true, IsAsync = true }) { Body = HandBuiltModel.Block(statements) };
        return EmittedMethod(run);
    }

    private static InvocationExpression Awaited(Expression task)
    {
        var drop = ((ClassType)((ConstructedType)task.Type).Definition).MethodsList.Single(method => method.Name == "Drop");
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), task, "Drop", drop.ReturnType), [], drop.ReturnType, drop, []);
    }

    private StructType Struct(string name, bool linear, bool dropped = false)
    {
        var type = HandBuiltModel.Struct(name);
        type.Modifiers = new MemberModifiers { IsOwned = !linear, Discipline = linear ? SubstructuralDiscipline.Linear : SubstructuralDiscipline.None };
        if(dropped)
        {
            type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });
        }

        type.ConstructorsList.Add(new Constructor(name, type, [new Parameter("id", f.Int32)], default) { DeclaringType = type });
        return type;
    }

    private ClassType Changeable(ClassType type)
    {
        type.FieldsList.Add(new Field("Rpm", f.Int32, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = type });
        return type;
    }

    private Method Looking(IMistType lease)
    {
        var lent = new Parameter("l", lease, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        return new Method("Look", f.Void, [lent], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private StructType Lease()
    {
        f.Lease.ConstructorsList.Add(new Constructor("Lease", f.Lease, [new Parameter("id", f.Int32)], default) { DeclaringType = f.Lease });
        return f.Lease;
    }
}