using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

public sealed class NamedAllocationElementTypeTests : ProgramModelProbe
{
    public NamedAllocationElementTypeTests()
        : base("MistNamedAllocation_")
    {
    }

    protected override string Fixtures { get; } = "";

    protected override string Preamble { get; } = "";

    [Theory]
    [InlineData("new")]
    [InlineData("stackalloc")]
    [Trait("Tier", "3")]
    public void AComputedSizeRemainsAnInvocationAndClosesTheLength(string allocationKind)
    {
        var model = Build(Source($"var actual = {allocationKind} PairAlias<int>[Size()];"), out var diagnostics);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var allocation = Initializer(model);
        var size = allocation switch
        {
            ArrayCreationExpression array => array.Size,
            StackallocExpression stack => stack.Size,
            _ => throw new InvalidOperationException($"Unexpected allocation kind {allocation.GetType().Name}."),
        };

        var invocation = Assert.IsType<InvocationExpression>(size);
        Assert.NotNull(invocation.Method);
        Assert.Equal("Size", invocation.Method.Name);
        Assert.Empty(invocation.Arguments);
        Assert.Same(model.TypesByFQN["Standard.Int32"], invocation.Type);
        var length = Assert.IsType<CapturedValue>(Assert.IsType<ConstructedType>(allocation.Type).TypeArguments[1]);
        Assert.Same(model.TypesByFQN["Standard.Int32"], length.Domain);
        Assert.Same(size, length.Capture.Initializer);
    }

    private static LocalDeclarationStatement[] Declarations(ProgramModelClass model)
    {
        var probe = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]);
        var body = probe.MethodsList.Single(method => method.Name == "Run").Body;
        Assert.NotNull(body);

        return body.Statements.OfType<LocalDeclarationStatement>().ToArray();
    }

    private static Expression Initializer(ProgramModelClass model)
    {
        var initializer = Assert.Single(Declarations(model)).Initializer;
        Assert.NotNull(initializer);

        return initializer;
    }

    private static string Source(string statements)
    {
        return $$"""
            namespace Ns
            {
                public struct Point
                {
                    public int x;
                    public Point(int value) { x = value; }
                }

                public struct Pair<T> { public int first; public int second; }
                public struct ConstructorCarrier<T> where T : new(int) { public int count; }
                public struct NonStampable<T> { public T value; }
                public ref struct RefPoint { public int x; }
                public class Owner { public int x; }
                public type IntPair = Pair<int>;
            }

            namespace Probe
            {
                public struct Pair<T> { public int first; public int second; }
                type PointAlias = Ns.Point;
                type PairAlias<T> = Ns.Pair<T>;
                type IntPairAlias = Ns.Pair<int>;
                type PairAliasChain<T> = PairAlias<T>;
                type OwnerAlias = Ns.Owner;

                public class Probe
                {
                    public static void Run()
                    {
                        {{statements}}
                    }

                    public static int Size() { return 2; }
                }
            }
            """;
    }
}