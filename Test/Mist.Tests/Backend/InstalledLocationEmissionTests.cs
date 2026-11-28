using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// The C# the backend writes where ownership-v3 Requirement 7.1 holds a value by location: a context value of a
/// <c>linear</c> or <c>affine</c> struct, read and released in the box the context holds it in, and a ref struct local in
/// async code, released before an await. Both programs print the same whether or not a copy is taken until something
/// changes the value, so the emitted text is what is asserted.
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
    [InlineData(true, "object __e1 = new Grip(1);", "System.Runtime.CompilerServices.Unsafe.Unbox<Grip>(__e1).Drop();")]
    [InlineData(false, "var __e1 = new Grip(1);", "__e1.Drop();")]
    public void AWithInstallsALinearStructItIsGivenAndReleasesTheValueItInstalled(bool linear, string installed, string released)
    {
        var grip = Struct("Grip", linear, dropped: true);
        var emitted = Emitted(HandBuiltModel.Block(With(f.New(1, grip), HandBuiltModel.Block())));

        Assert.Contains(installed, emitted, StringComparison.Ordinal);
        Assert.Contains("MistContext.Push<Grip>(__e1);", emitted, StringComparison.Ordinal);
        Assert.Contains(released, emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefStructLocalInAsyncCodeIsReleasedBeforeTheAwaitThatFollowsItsLastUse(bool refStruct)
    {
        var lease = refStruct ? Lease() : Struct("Grip", linear: true, dropped: true);
        var l = f.Local("l", lease);
        var look = Looking(lease);

        var emitted = Emitted(HandBuiltModel.Block(Declare(l, f.New(1, lease)), Run(f.Call(look, Ref(l))), Run(f.Call(f.Producing(f.Task))), Run(f.Call(f.Risky))));

        Assert.Equal(refStruct, emitted.IndexOf("l.Drop();", StringComparison.Ordinal) < emitted.IndexOf("await ", StringComparison.Ordinal));
        Assert.Contains("await ", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefStructLocalUsedAfterAnAwaitHasTheTaskCompletedInPlace()
    {
        var lease = Lease();
        var l = f.Local("l", lease);
        var look = Looking(lease);

        var emitted = Emitted(HandBuiltModel.Block(Declare(l, f.New(1, lease)), Run(f.Call(f.Producing(f.Task))), Run(f.Call(look, Ref(l)))));

        Assert.DoesNotContain("await ", emitted, StringComparison.Ordinal);
        Assert.Contains("MistTasks.Complete(", emitted, StringComparison.Ordinal);
        Assert.Contains("l.Drop();", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AReplaceTakesItsSlotScopedSoItsResultOutlivesTheSlot()
    {
        var writer = new Backends.CSharpTranspiler.Emitter.CSharpWriter();
        ExchangeLowering.Emit(writer);

        Assert.Contains("public static T Replace<T>(T value, scoped ref T slot) where T : allows ref struct", writer.ToString(), StringComparison.Ordinal);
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