using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class AsyncLoanRuntime
{
    [field: ThreadStatic]
    public static bool Used { get; set; }

    public static string PlainType(string payload)
    {
        LifetimeLowering.RequireRuntime();
        Used = true;
        return $"{TypeNames.Of("MistAsyncLoan")}<{payload}>";
    }

    public static void Emit(CSharpWriter writer)
    {
        var cell = TypeNames.Of("System.Runtime.CompilerServices.StrongBox");
        var runtime = TypeNames.Of("MistOwnership");
        writer.WriteLine("#nullable enable");
        writer.WriteBlankLine();
        writer.WriteLine("public sealed class MistAsyncOptionalLoan<T> where T : struct");
        using(writer.Block())
        {
            writer.WriteLine($"private readonly {runtime}.LoanLocation<T?> optional;");
            writer.WriteLine($"private readonly {runtime}.LoanLocation<T> standalone;");
            writer.WriteBlankLine();
            writer.WriteLine($"private MistAsyncOptionalLoan({runtime}.LoanLocation<T?> optional, {runtime}.LoanLocation<T> standalone)");
            using(writer.Block())
            {
                writer.WriteLine("this.optional = optional;");
                writer.WriteLine("this.standalone = standalone;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"internal static MistAsyncOptionalLoan<T> FromOptional({runtime}.LoanLocation<T?> value) => new(value, null!);");
            writer.WriteLine($"internal static MistAsyncOptionalLoan<T> FromStandalone({runtime}.LoanLocation<T> value) => new(null!, value);");
            writer.WriteLine($"internal static MistAsyncOptionalLoan<T> HoldOptional(T? value) => FromOptional({runtime}.CellLocation(new {cell}<T?>(value)));");
            writer.WriteLine($"internal static MistAsyncOptionalLoan<T> HoldStandalone(T value) => FromStandalone({runtime}.CellLocation(new {cell}<T>(value)));");
            writer.WriteBlankLine();
            writer.WriteLine("public T? Value => standalone is null ? optional() : standalone();");
            writer.WriteLine($"public ref T Member => ref (standalone is null ? ref {runtime}.NarrowedPayload(in optional()) : ref standalone());");
            writer.WriteLine("public MistAsyncOptionalLoan<T>? WhenPresent() => standalone is not null || optional().HasValue ? this : null;");
            writer.WriteLine("public bool IsStandalone => standalone is not null;");
            writer.WriteLine("public ref T? Native => ref optional();");
            writer.WriteLine("internal MistAsyncLoan<T> AsPlain() => new(() => ref Member);");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public sealed class MistAsyncLoan<T>");
        using(writer.Block())
        {
            writer.WriteLine($"private readonly {runtime}.LoanLocation<T> location;");
            writer.WriteLine($"internal MistAsyncLoan({runtime}.LoanLocation<T> location) => this.location = location;");
            writer.WriteLine($"private MistAsyncLoan({cell}<T> cell) : this({runtime}.CellLocation(cell)) => NativeCell = cell;");
            writer.WriteLine($"internal static MistAsyncLoan<T> Hold(T value) => new(new {cell}<T>(value));");
            writer.WriteLine("internal static MistAsyncLoan<T> Receiving(MistAsyncLoan<T> receiver) => typeof(T).IsValueType ? receiver : Hold(receiver.Value);");
            writer.WriteLine($"public static implicit operator MistAsyncLoan<T>({cell}<T> cell) => new(cell);");
            writer.WriteLine($"internal {cell}<T> NativeCell {{ get; }} = null!;");
            writer.WriteLine("public ref T Value => ref location();");
        }
    }
}