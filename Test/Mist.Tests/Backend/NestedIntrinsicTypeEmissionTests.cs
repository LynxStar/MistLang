// how a nested type of a constructed generic is spelled in C#. Foreach never names
// an enumerator's type, so a local holding one is what spells it. Built over the real Standard sources
// for the intrinsic cases and a probe type for the user case; the emitted text is asserted because a
// program printing the right value is equally consistent with `var`. The array case is the struct
// ArrayEnumeration generates.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class NestedIntrinsicTypeEmissionTests
{
    private const string Box = """
        public class Box<T>
        {
            public class Wrapper
            {
                public static string Info() { return "wrapper"; }

                public static Wrapper Make() { return new Wrapper(); }
            }
        }
        """;

    [Fact]
    [Trait("Tier", "4")]
    public void ASpanEnumeratorLocalIsSpelledThroughItsInstantiation()
    {
        var emitted = Emit("Span<int> buffer = stackalloc int[2];\nvar e = buffer.GetEnumerator();");

        Assert.Contains("global::System.Span<int>.Enumerator e = buffer.GetEnumerator();", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "4")]
    public void ASpanEnumeratorNamedInTypePositionSpellsTheSame()
    {
        var emitted = Emit("Span<int> buffer = stackalloc int[2];\nSpan<int>.Enumerator e = buffer.GetEnumerator();");

        Assert.Contains("global::System.Span<int>.Enumerator e = buffer.GetEnumerator();", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "4")]
    public void AReadOnlySpanEnumeratorLocalIsSpelledThroughItsInstantiation()
    {
        var emitted = Emit("ReadOnlySpan<int> buffer = stackalloc int[2];\nvar e = buffer.GetEnumerator();");

        Assert.Contains("global::System.ReadOnlySpan<int>.Enumerator e = buffer.GetEnumerator();", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnArrayEnumeratorLocalIsTheBackendsStruct()
    {
        ArrayEnumeration.Reset();
        var emitted = Emit("int[] xs = [1, 2, 3];\nvar e = xs.GetEnumerator();\nint first = e.Current;");

        Assert.Contains("MistArrayEnumerator<int> e = new MistArrayEnumerator<int>(xs);", emitted, StringComparison.Ordinal);
        Assert.Contains("int first = e.Current;", emitted, StringComparison.Ordinal);
        Assert.True(ArrayEnumeration.Used());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheGeneratedStructHasTheDeclaredShape()
    {
        var writer = new CSharpWriter();
        ArrayEnumeration.Emit(writer);
        var runtime = writer.ToString();

        Assert.Contains("internal struct MistArrayEnumerator<T> : global::System.Collections.Generic.IEnumerator<T>", runtime, StringComparison.Ordinal);
        Assert.Contains("public bool MoveNext()", runtime, StringComparison.Ordinal);
        Assert.Contains("public T Current", runtime, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "4")]
    public void AUserNestedTypeThroughAnInstantiationIsSpelledUnderIt()
    {
        var emitted = Emit("var info = Box<int>.Wrapper.Info();", Box);

        Assert.Contains("string info = global::Probe.Box<int>.Wrapper.Info();", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "4")]
    public void ALocalHoldingAUserNestedTypeIsSpelledUnderTheInstantiation()
    {
        var emitted = Emit("var made = Box<int>.Wrapper.Make();", Box);

        Assert.Contains("global::Probe.Box<int>.Wrapper made = global::Probe.Box<int>.Wrapper.Make();", emitted, StringComparison.Ordinal);
    }

    private static string Emit(string statements, string extraTypes = "")
    {
        var model = StandardModelProbe.Build(statements, out var built, extraTypes);
        Assert.Empty(built.Where(d => d.Severity == DiagnosticSeverity.Error));

        var run = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(m => m.Name == "Run");
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        Assert.NotNull(run.Body);

        using(IntrinsicSupply.Enter(model, Type.GetType))
        using(AsyncPromotion.Enter(model))
        {
            BodyEmitter.EmitMethodBody(run, run.Body, writer, diagnostics);
        }

        Assert.Empty(diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));
        return writer.ToString();
    }
}