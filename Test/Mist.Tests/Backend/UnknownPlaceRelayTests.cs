using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownPlaceRelayTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    private readonly QualifiedFixture shape = new();
    private readonly ClassType box;
    private readonly StructType point;
    private readonly Field x;
    private readonly Field at;

    public UnknownPlaceRelayTests()
    {
        box = shape.Fragment.Class("Box");
        box.Assembly = Source;
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");
        point = shape.Fragment.Struct("Point");
        x = OwnedSlotFragments.Hold(point, "X", shape.Integer);
        at = OwnedSlotFragments.Hold(box, "At", point);
    }

    [Fact]
    public void AWriteInsideAValueReachesItsStorageThroughTheClass()
    {
        var write = Write(View(box), at);
        using var relays = UnknownPlaceRelays.Enter([write]);
        var name = $"{TypeNames.Of("MistǀPlace0")}<{TypeNameEmitter.Emit(point)}>";

        Assert.StartsWith($"(({name})(object)view).At.X = ", Render(write), StringComparison.Ordinal);
        Assert.Equal([name], UnknownPlaceRelays.Bases(box));
        Assert.Empty(UnknownPlaceRelays.Bases(point));
        Assert.Contains($"ref {TypeNameEmitter.Emit(point)} {name}.At => ref this.At;", Answers(box), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Public, false)]
    [InlineData(Accessibility.Internal, false)]
    [InlineData(Accessibility.Protected, true)]
    public void AFieldOfANamedBaseIsWrittenThroughTheBaseUnlessOnlyItsHeirsMayNameIt(Accessibility accessibility, bool relayed)
    {
        var root = shape.Fragment.Class("Root");
        root.Assembly = Source;
        box.BaseType = root;
        var held = new Field("Held", point, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = accessibility }) { DeclaringType = root };
        root.FieldsList.Add(held);
        var write = Write(View(box), held);
        using var relays = UnknownPlaceRelays.Enter([write]);

        var place = relayed ? $"(({TypeNames.Of("MistǀPlace0")}<{TypeNameEmitter.Emit(point)}>)(object)view).At" : $"(({TypeNameEmitter.Emit(root)})(object)view).Held";
        Assert.StartsWith($"{place}.X = ", Render(write), StringComparison.Ordinal);
        Assert.Equal(relayed, UnknownPlaceRelays.Bases(root).Any());
    }

    [Fact]
    public void AStructClosedWithUnknownIsWrittenInItsBox()
    {
        var plain = shape.Fragment.Struct("Plain");
        plain.Assembly = Source;
        _ = DeclarationFragments.Parameter(plain, plain.Scope, "T");
        var write = Write(View(plain), OwnedSlotFragments.Hold(plain, "At", point));
        using var relays = UnknownPlaceRelays.Enter([write]);

        Assert.StartsWith($"(({TypeNames.Of("MistǀPlace0")}<{TypeNameEmitter.Emit(point)}>)(object)view).At.X = ", Render(write), StringComparison.Ordinal);
        Assert.Contains(".AsRef(in this.At);", Answers(plain), StringComparison.Ordinal);
    }

    [Fact]
    public void AStructHeldAsItsOwnTypeIsWrittenInPlace()
    {
        var plain = shape.Fragment.Struct("Plain");
        plain.Assembly = Source;
        _ = DeclarationFragments.Parameter(plain, plain.Scope, "T");
        var view = View(plain);
        var write = Write(view, OwnedSlotFragments.Hold(plain, "At", point));
        using var relays = UnknownPlaceRelays.Enter([write]);
        ViewedStructs.Unbox(view.Local);

        Assert.StartsWith("view.At.X = ", Render(write), StringComparison.Ordinal);
    }

    [Fact]
    public void AFieldThatIsOnlyReadOrStoredWholeIsLeftToTheRuntimeBinder()
    {
        var read = Read(Read(View(box), at), x);
        var stored = OwnedSlotFragments.Assign(Read(View(box), OwnedSlotFragments.Hold(box, "Count", shape.Integer)), HandBuiltModel.Literal(shape.Integer));
        using var relays = UnknownPlaceRelays.Enter([read, stored]);

        Assert.Equal("view.At.X", Render(read));
        Assert.False(UnknownPlaceRelays.Used);
        Assert.Empty(UnknownPlaceRelays.Bases(box));
    }

    [Fact]
    public void AWriteAtAClosingCSharpCanNameIsNotRelayed()
    {
        var view = OwnedSlotFragments.Ref(new LocalVariable("view", new ConstructedType(box, [shape.Integer])));
        var write = Write(view, at);
        using var relays = UnknownPlaceRelays.Enter([write]);

        Assert.StartsWith("view.At.X = ", Render(write), StringComparison.Ordinal);
    }

    [Fact]
    public void TwoWritesOfOneFieldShareTheirRelay()
    {
        using var relays = UnknownPlaceRelays.Enter([Write(View(box), at), Write(View(box), at)]);

        _ = Assert.Single(UnknownPlaceRelays.Bases(box));
    }

    [Theory]
    [InlineData(false, "((MistǀPlace0<Point>)(object)view).At.Step()")]
    [InlineData(true, "view.At.Step()")]
    public void AMemberWhoseBodyIsNotSeenIsRunOnTheStorageUnlessItsStructIsReadonly(bool isReadonly, string expected)
    {
        point.Modifiers = point.Modifiers with { IsReadonly = isReadonly, IsIntrinsic = true };
        var step = new Method("Step", shape.Integer, [], DeclarationFragments.Public) { DeclaringType = point };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Read(View(box), at), step.Name, shape.Integer);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], shape.Integer, step, []);
        using var relays = UnknownPlaceRelays.Enter([call]);

        Assert.Equal(expected, Render(call));
    }

    [Fact]
    public void AWriteNothingReachesIsRefused()
    {
        box.Assembly = MistAssembly.Synthetic;
        var write = Write(View(box), at);
        using var relays = UnknownPlaceRelays.Enter([write]);
        var diagnostics = new DiagnosticBag();

        _ = BodyEmitter.Render(write, diagnostics);

        Assert.Equal("MIST0209", Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALocationReachedThroughTheRelayIsNotHeldAcrossAnAwait(bool isCompound)
    {
        var lifetime = new LifetimeFragments();
        var target = Read(Read(View(box), at), x);
        var awaited = LifetimeFragments.Drop(lifetime.Local("pending", lifetime.ValueTaskOf(shape.Integer)));
        Expression write = isCompound
            ? new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, awaited, shape.Integer, null, default)
            : OwnedSlotFragments.Assign(target, awaited);
        using var relays = UnknownPlaceRelays.Enter([write]);
        var diagnostics = new DiagnosticBag();

        var rendered = BodyEmitter.Render(write, diagnostics);

        Assert.Equal(isCompound ? [BackendDiagnostics.LentLocationInAsync.Number] : [], diagnostics.ToImmutableArray().Select(finding => finding.Number));
        Assert.True(isCompound || rendered.Contains(").Store(", StringComparison.Ordinal), rendered);
    }

    private AssignmentExpression Write(Expression view, Field held)
    {
        return OwnedSlotFragments.Assign(Read(Read(view, held), x), HandBuiltModel.Literal(shape.Integer, 5));
    }

    private static LocalReferenceExpression View(ConcreteType holder)
    {
        return OwnedSlotFragments.Ref(new LocalVariable("view", new ConstructedType(holder, [UnknownType.Instance])));
    }

    private static MemberAccessExpression Read(Expression holder, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), holder, field.Name, field.Type, member: new FieldResult(field, holder.Type, []));
    }

    private static string Render(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }

    private static string Answers(MemberType type)
    {
        var writer = new CSharpWriter();
        var emitted = false;
        UnknownPlaceRelays.EmitAnswers(type, writer, ref emitted);
        return writer.ToString();
    }
}