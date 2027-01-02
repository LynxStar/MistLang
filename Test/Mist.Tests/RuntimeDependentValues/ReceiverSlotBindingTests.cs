using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using BodyBinder = Mist.ProgramModel.Construction.Binding.BodyBinder;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// An indexer or a method group reached through a value is given its closing by
/// <see cref="ProgramModel.Construction.Binding.ReceiverSlots"/> (runtime-dependent-values Requirement 7.6).
/// </summary>
[Trait("Tier", "2")]
public sealed class ReceiverSlotBindingTests
{
    private readonly RuntimeSlotFragments fixture = new();

    public ReceiverSlotBindingTests()
    {
        var (array, _) = fixture.Array();
        var keyed = fixture.Class("Keyed<>");
        var capacity = fixture.Slot(keyed, "Capacity");
        fixture.Constrain(capacity, ComparisonKind.GreaterThanOrEqual, 0);
        var items = fixture.Close(array, fixture.Int, capacity);
        keyed.IndexersList.Add(new Indexer(items, [new Parameter("key", items)], DeclarationFragments.Public)
        {
            DeclaringType = keyed,
            Getter = new PropertyAccessor(),
        });
        _ = RuntimeSlotFragments.Method(keyed, "Load", false, fixture.Binding.Built.Type("Void"), items);
        _ = BindingFragments.Parameter(RuntimeSlotFragments.Method(keyed, "Fill", false, items, items), "T");
        _ = RuntimeSlotFragments.Method(keyed, "Copy", false, fixture.Close(keyed, capacity));

        var n = BodyBinder.ParameterLocal(new Parameter("n", fixture.Int));
        var m = BodyBinder.ParameterLocal(new Parameter("m", fixture.Int));
        fixture.Binding.Scope.DeclareLocal(n, HandBuiltModel.Node(), fixture.Binding.Diagnostics);
        fixture.Binding.Scope.DeclareLocal(m, HandBuiltModel.Node(), fixture.Binding.Diagnostics);
        var capture = new SlotCapture(n.Name, capacity.ValueContract!, fixture.Int, HandBuiltRefinements.Read(n), 0);
        _ = fixture.Binding.Local("q", fixture.Close(keyed, capture.Value));
    }

    private Expression? Initializer(string text)
    {
        var statement = Assert.Single(fixture.Binding.BindStatements(text).Statements);
        return Assert.IsType<LocalDeclarationStatement>(statement).Initializer;
    }

    private static IMistType Length(IMistType? array)
    {
        return Assert.IsType<ConstructedType>(array).TypeArguments[1];
    }

    [Fact]
    public void AnIndexerThroughAPlainReadTakesAndReturnsTheReceiversOwnSlot()
    {
        var index = Assert.IsType<IndexExpression>(Initializer("var plain = q[new int[m]];"));
        var own = Assert.Single(index.Captures);
        var read = Assert.IsType<MemberAccessExpression>(own.Initializer);

        Assert.Equal("q", Assert.IsType<LocalReferenceExpression>(read.Receiver).Local.Name);
        Assert.Equal("Capacity", read.MemberName);
        Assert.Same(own, Assert.IsType<CapturedValue>(Length(index.ParameterType)).Capture);
        Assert.Same(own, Assert.IsType<CapturedValue>(Length(index.Type)).Capture);
    }

    [Fact]
    public void AnIndexerThroughACallsResultKeepsTheTypesClosing()
    {
        var index = Assert.IsType<IndexExpression>(Initializer("var copied = q.Copy()[new int[m]];"));
        var receiver = Assert.IsType<ConstructedType>(index.Receiver.Type);

        Assert.Empty(index.Captures);
        Assert.Same(receiver.TypeArguments[0], Length(index.ParameterType));
    }

    [Fact]
    public void AMethodGroupThroughAPlainReadTakesTheReceiversOwnSlotAndOwnsItsCapture()
    {
        var reference = Assert.IsType<FunctionReferenceExpression>(Initializer("func<int[m], void> grouped = q.Load;"));
        var own = Assert.Single(reference.Captures);
        var read = Assert.IsType<MemberAccessExpression>(own.Initializer);

        Assert.Equal("q", Assert.IsType<LocalReferenceExpression>(read.Receiver).Local.Name);
        Assert.Equal("Capacity", read.MemberName);
        Assert.Same(own, Assert.IsType<CapturedValue>(Length(Assert.Single(reference.ClosedParameterTypes))).Capture);
    }

    [Fact]
    public void AMethodGroupThroughACallsResultKeepsTheTypesClosing()
    {
        var reference = Assert.IsType<FunctionReferenceExpression>(Initializer("func<int[m], void> copiedGroup = q.Copy().Load;"));
        var receiver = Assert.IsType<ConstructedType>(reference.Receiver?.Type);

        Assert.Empty(reference.Captures);
        Assert.Same(receiver.TypeArguments[0], Length(Assert.Single(reference.ClosedParameterTypes)));
    }

    [Fact]
    public void StatedTypeArgumentsKeepTheCaptureOfTheReceiversOwnSlot()
    {
        var call = Assert.IsType<InvocationExpression>(Initializer("var filled = q.Fill<Int32>(new int[m]);"));
        var reference = Assert.IsType<FunctionReferenceExpression>(Initializer("func<int[m], int[m]> stated = q.Fill<Int32>;"));

        Assert.Same(Assert.Single(call.Captures), Assert.IsType<CapturedValue>(Length(call.Type)).Capture);
        Assert.Same(Assert.Single(reference.Captures), Assert.IsType<CapturedValue>(Length(Assert.Single(reference.ClosedParameterTypes))).Capture);
    }
}