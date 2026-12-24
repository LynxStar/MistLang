using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "3")]
public sealed class SlotStampBindingTests : ProgramModelProbe
{
    public SlotStampBindingTests()
        : base("MistSlotStampBinding_")
    {
    }

    protected override string Fixtures { get; } = """
        public struct P
        {
            public int Y = 7;
        }

        public struct Box<T> where T : stampable
        {
            public T Item;
        }

        public abstract IMaker
        {
            T[2] Make<T>() where T : stampable;
            Box<T>[2] Boxes<T>() where T : stampable;
        }

        public class Maker : IMaker
        {
            public T[2] Make<T>() where T : stampable
            {
                return new T[2];
            }

            public Box<T>[2] Boxes<T>() where T : stampable
            {
                return new Box<T>[2];
            }
        }

        public class Caller
        {
            public static int Run(IMaker maker)
            {
                return maker.Make<P>()[0].Y + maker.Boxes<P>()[0].Item.Y;
            }
        }

        public struct Entry<Id, E>
        {
            public int State = 7;
        }

        public abstract IStore<Id>
        {
            int Load<E>();
        }

        public class Memory<Tag, Id> : IStore<Id>
        {
            public int Load<E>()
            {
                var entries = new Entry<(Tag, Id), E>[2];
                return entries[0].State;
            }
        }

        public class Reader
        {
            public static int Run()
            {
                IStore<int> numbers = new Memory<bool, int>();
                IStore<string> texts = new Memory<char, string>();
                return numbers.Load<P>() + texts.Load<Caller>();
            }
        }

        public abstract ICounter
        {
            int Count<K>();
        }

        public class Tally<T> : ICounter
        {
            public int Count<K>()
            {
                var entries = new Entry<T, K>[2];
                return entries[0].State;
            }
        }

        public abstract IFoo<A>
        {
            int Foo();
        }

        public struct Whole : IFoo<int>
        {
            public int Foo() { return 1; }
        }

        public struct Truth : IFoo<bool>
        {
            public int Foo() { return 2; }
        }

        public struct Duo<A, B> where B : IFoo<A>
        {
            public int N = 7;
        }

        public class Fill
        {
            public static X One<X>() where X : stampable
            {
                var filled = new X[2];
                return filled[1];
            }
        }

        public class Bank<T> where T : stampable
        {
            public int Go<W>() where W : IFoo<T>, stampable
            {
                return Fill.One<Duo<T, W>>().N;
            }
        }

        public class Teller
        {
            public static int Run()
            {
                return new Bank<int>().Go<Whole>() + new Bank<bool>().Go<Truth>();
            }
        }
        """;

    protected override string Preamble { get; } = "";

    [Theory]
    [InlineData("Make", "Probe.P")]
    [InlineData("Boxes", "Probe.Box<Probe.P>")]
    public void AMethodAnsweringASlot_IsBoundToWhatTheSlotIsCalledWith(string method, string expected)
    {
        Assert.Contains(expected, Closed("Probe.Maker", method));
    }

    [Fact]
    public void AStampableParameter_IsBoundToNoPairThatBreaksAConstraintBetweenItsArguments()
    {
        Assert.Equal(["Probe.Duo<bool, Probe.Truth>", "Probe.Duo<int, Probe.Whole>"], Closed("Probe.Fill", "One"));
    }

    [Fact]
    public void ABodyThatRegistersAClosingItself_IsOfferedNoPairThatBreaksAConstraintBetweenItsArguments()
    {
        var offered = StampInstantiations.Candidates(Model()).Select(TypeNameEmitter.Emit).Where(name => name.StartsWith("Probe.Duo<", StringComparison.Ordinal)).ToList();

        Assert.Contains("Probe.Duo<bool, Probe.Truth>", offered);
        Assert.DoesNotContain("Probe.Duo<bool, Probe.Whole>", offered);
        Assert.DoesNotContain("Probe.Duo<int, Probe.Truth>", offered);
    }

    [Fact]
    public void AMethodAnsweringASlot_IsClosedWithTheTypeThatAnswersTheAbstractItIsCalledThrough()
    {
        Assert.Equal(["Probe.Entry<(bool, int), Probe.P>", "Probe.Entry<(char, string), Probe.Caller>"], Closed("Probe.Memory<,>", "Load"));
    }

    [Fact]
    public void AMethodAnsweringASlot_IsClosedWithEveryTypeThatMayAnswerAnAbstractThatNamesNoneOfItsArguments()
    {
        var closings = Enumerable.Range(0, 17).ToList();
        var callers = string.Concat(closings.Select(ordinal =>
            $"public class C{ordinal} {{ public static int Run() {{ ICounter counter = new Tally<C{ordinal}>(); return counter.Count<C{ordinal}>(); }} }}\n"));

        Assert.Equal(
            closings.SelectMany(first => closings.Select(second => $"Probe.Entry<Probe.C{first}, Probe.C{second}>")).Order(StringComparer.Ordinal),
            Closed("Probe.Tally<>", "Count", callers).Order(StringComparer.Ordinal));
    }

    private IEnumerable<string> Closed(string type, string method, string callers = "")
    {
        var model = Model(callers);
        var answering = Assert.IsType<ClassType>(model.TypesByFQN[type]).MethodsList.Single(candidate => candidate.Name == method);
        var element = BodyWalker.DescendantsAndSelf(answering.Body!).OfType<ArrayCreationExpression>().Single().ElementType;

        return StampInstantiations.Close(model, [element]).Select(TypeNameEmitter.Emit);
    }

    private ProgramModelClass Model(string callers = "")
    {
        var model = Build($"using Standard;\nnamespace Probe;\n{Fixtures}\n{callers}", out var diagnostics);

        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        return model;
    }
}