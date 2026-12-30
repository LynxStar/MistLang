// Tier 3 (Component): the conversions between a newtype and a copyable source it clones (newtypes spec
// Requirements 2.4-2.7): out implicitly and losslessly, in only by a cast calling the newtype's conversion.

using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class NewtypeConversionDecisionTests : ProgramModelProbe
{
    private static readonly string[] Ids =
    [
        "MIST0149", "MIST0152", "MIST0157", "MIST0158",
        "MIST0153",
        "MIST0151", "MIST0155", "MIST0390", "MIST0506",
        "MIST0386", "MIST0301",
        "MIST0193", "MIST0403",
    ];

    public NewtypeConversionDecisionTests()
        : base("MistNewtypeConversion_")
    {
    }

    protected override string Fixtures { get; } = """
        public struct Point
        {
            private int hidden;
            public int X;

            public Point(int x)
            {
                this.X = x;
                this.hidden = x;
            }
        }

        public abstract IPriced
        {
            int Price();
        }

        public readonly class Money
        {
            public int Amount { get; }

            public Money(int amount)
            {
                this.Amount = amount;
            }

            public int ReadPrice() { return Amount; }
        }

        with Money : IPriced
        {
            ReadPrice as Price;
        }

        public class Entity
        {
            public int Id;

            public Entity(int id)
            {
                this.Id = id;
            }
        }

        public class Reading
        {
            public Reading() { }

            public static implicit operator Point(Reading r) { return new Point(1); }
        }

        public class Gauge
        {
            public Gauge() { }

            public static implicit operator Position(Gauge g) { return (Position)new Point(2); }
        }

        public class Sink
        {
            public static int Take(Point point) { return 1; }

            public static int Take(unknown anything) { return 2; }
        }

        public struct Pair<A, B>
        {
            private A first;
            public B Second;

            public Pair(A first, B second)
            {
                this.first = first;
                this.Second = second;
            }
        }

        public readonly class Held<T>
        {
            public T Item { get; }

            public Held(T item)
            {
                this.Item = item;
            }
        }

        public class Crate<T>
        {
            public T Item;

            public Crate(T item)
            {
                this.Item = item;
            }
        }

        public class Wrapper
        {
            public Wrapper() { }

            public static implicit operator Wrapper(Held<int> held) { return new Wrapper(); }
        }

        extension(Point self)
        {
            public int Doubled() { return self.X + self.X; }
        }

        extension(Held<int> self)
        {
            public int Doubled() { return self.Item + self.Item; }
        }

        public readonly class Node<T>
        {
            public T Item { get; }
            public Node<T>? Next { get; }

            public Node(T item)
            {
                this.Item = item;
            }
        }

        public struct Tagged<T, params TRest>
        {
            public T First;

            public Tagged(T first)
            {
                this.First = first;
            }
        }

        type Position = new Point;
        type Coord = new Point;
        type Chain<T> = new Node<T>;
        type IntChain = new Node<int>;
        type Packed<T, params TRest> = new Tagged<T, TRest...>;
        type Kept<K> = new Held<K>;
        type Again<A> = new Kept<A>;
        type Swapped<X, Y> = new Pair<Y, X>;
        type Crated<C> = new Crate<C>;
        type IntPair = new Pair<int, string>;
        type Cash = new Money;
        type Actor = new Entity;
        """;

    protected override string Preamble { get; } = """
        var point = new Point(3);
        var position = new Position(4);
        var money = new Money(5);
        var cash = new Cash(6);
        var entity = new Entity(7);
        var actor = new Actor(8);
        var reading = new Reading();
        var pair = new Pair<int, string>(1, "a");
        var intPair = new IntPair(2, "b");
        var kept = new Kept<int>(9);
        var again = new Again<int>(10);
        var swapped = new Swapped<int, string>("c", 3);
        var keptInATuple = (kept, 1);
        Kept<int> | Entity keptOrEntity = kept;
        Position? maybePosition = position;
        unknown boxedPosition = position;
        """;

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("Actor entersAMutableClassByCast = (Actor)entity;")]
    [InlineData("Entity leavesAMutableClassByCast = (Entity)actor;")]
    [InlineData("Crated<int> entersAMutableGenericClassByCast = (Crated<int>)new Crate<int>(1);")]
    [InlineData("Crate<int> leavesAMutableGenericClassByCast = (Crate<int>)new Crated<int>(1);")]
    public void ACastBetweenAMutableClassAndItsNewtype_CopiesThroughTheDerivedClone(string statement)
    {
        Assert.Empty(Analyse(statement));
    }

    [Fact]
    [Trait("Tier", "3")]
    public void ACloneOfACloneLeaves_AsItsImmediateSourceFreelyAndForTheRootThroughOneRecordedCopy()
    {
        Assert.IsNotType<ImplicitConversionExpression>(DeclarationIn("Kept<int> toTheSource = again;", "", "").Initializer);

        var conversion = InitializerOf<ImplicitConversionExpression>("Held<int> toTheRoot = again;");

        Assert.True(conversion.Operator?.CopiesClone);
        Assert.Equal("Probe.Kept<Int32>", conversion.Type.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void ACastIntoACloneOfAClone_CallsItsConversionFromItsImmediateSourceAtThatInstance()
    {
        var cast = InitializerOf<CastExpression>("var entered = (Again<int>)kept;");

        Assert.True(cast.Operator?.CopiesClone);
        Assert.Equal("Probe.Kept<Int32>", cast.ParameterType?.FullyQualifiedName);
        Assert.Equal("Probe.Again<Int32>", cast.Type.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("IPriced intoAnAbstractOnlyTheSourceConformsTo = cash;")]
    [InlineData("IPriced? intoAnOptionalAbstract = cash;")]
    public void ALeaveIntoAnAbstractOnlyTheSourceConformsTo_IsRecordedAsTheCopyItCalls(string statement)
    {
        var conversion = InitializerOf<ImplicitConversionExpression>(statement);

        Assert.True(conversion.Operator?.CopiesClone);
        Assert.Equal("Probe.Money", conversion.Type.FullyQualifiedName);
    }

    private List<Diagnostic> Analyse(string statement)
    {
        var model = BuildModel(statement, extraTypes: "", extraPreamble: "", out var buildDiagnostics);
        var findings = new DiagnosticBag();
        _ = ProgramAnalysisRunner.Run(model, findings);

        return [.. buildDiagnostics.Concat(findings.ToImmutableArray()).Where(d => Ids.Contains(d.Number.Value))];
    }
}