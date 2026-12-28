using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "4")]
public sealed class UnknownCovariantWideningTests : ProgramModelProbe
{
    public UnknownCovariantWideningTests()
        : base("MistUnknownWidening_")
    {
    }

    protected override string Fixtures { get; } = """
        public class MyList<T>
        {
            public int count;
            public T item0;

            public MyList()
            {
                this.count = 0;
            }

            public int Size()
            {
                return this.count;
            }

            public T GetAt(int index)
            {
                return this.item0;
            }

            public void Add(T value)
            {
                this.item0 = value;
            }
        }

        public struct MyBox<T>
        {
            public T item;
        }
        """;

    protected override string Preamble { get; } = """
        MyList<int> ints = new MyList<int>();
        """;

    [Fact]
    public void AClassGenericWidensToItsUnknownArgumentForm()
    {
        Assert.True(ConversionRelation.IsWithin(TypeOf("MyList<int>"), TypeOf("MyList<unknown>")));
    }

    [Fact]
    public void TheWideningIsKeyedOnUnknownAndNotOnOtherSupertypes()
    {
        Assert.True(ConversionRelation.IsWithin(TypeOf("int"), TypeOf("long")));
        Assert.False(ConversionRelation.IsWithin(TypeOf("MyList<int>"), TypeOf("MyList<long>")));
    }

    [Fact]
    public void TheWideningRunsOneWayOnly()
    {
        Assert.False(ConversionRelation.IsWithin(TypeOf("MyList<unknown>"), TypeOf("MyList<int>")));
    }

    [Fact]
    public void AStructGenericDoesNotWiden()
    {
        Assert.False(ConversionRelation.IsWithin(TypeOf("MyBox<int>"), TypeOf("MyBox<unknown>")));
    }

    /// <summary>
    /// What makes a widened receiver useful: the type parameter is bound to <c>unknown</c> at the call
    /// site, so a read-only member's result comes back as the top type rather than as the erased
    /// original.
    /// </summary>
    [Fact]
    public void AMemberReadThroughAWidenedReceiverYieldsUnknown()
    {
        var call = InitializerOf<InvocationExpression>(
            "var read = widened.GetAt(0);",
            extraPreamble: "MyList<unknown> widened = ints;");

        _ = Assert.IsType<UnknownType>(call.Type);
    }

    private IMistType TypeOf(string typeName)
    {
        return SingleLocal($"{typeName} probe_local = default({typeName});").Type;
    }
}