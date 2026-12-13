using Mist.Backends.CSharpTranspiler.Lowering;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The runtime support files a program's bodies asked for, written after the bodies because only
/// writing them discovers which are needed.
/// </summary>
internal static class RuntimeFiles
{
    public static void Emit(string outputDir, GeneratedFiles files)
    {
        Write(ContextLowering.Used(), "__Context.g.cs", ContextLowering.Emit, outputDir, files);
        Write(BorrowMarker.Used, "__Borrow.g.cs", BorrowMarker.Emit, outputDir, files);
        Write(IndexerLocations.Used, "__IndexLocation.g.cs", IndexerLocations.EmitRuntime, outputDir, files);
        Write(LifetimeLowering.Used(), "__Ownership.g.cs", LifetimeLowering.Emit, outputDir, files);
        Write(ArrayLowering.Used() || ArrayEnumeration.Used(), "__Array.g.cs", EmitArrays, outputDir, files);
        Write(TaskCombinators.Used(), "__Tasks.g.cs", TaskCombinators.Emit, outputDir, files);
        Write(InvariantCulture.Used(), "__Invariant.g.cs", InvariantCulture.Emit, outputDir, files);
        Write(ExchangeLowering.Used(), "__Exchange.g.cs", ExchangeLowering.Emit, outputDir, files);

        using(TypeNameEmitter.Oblivious())
        {
            Write(StorageStamping.Used(), "__Stamping.g.cs", StorageStamping.Emit, outputDir, files);
        }
    }

    private static void EmitArrays(CSharpWriter writer)
    {
        if(ArrayLowering.Used())
        {
            ArrayLowering.Emit(writer);
        }

        if(ArrayEnumeration.Used())
        {
            if(ArrayLowering.Used())
            {
                writer.WriteBlankLine();
            }

            ArrayEnumeration.Emit(writer);
        }
    }

    private static void Write(bool used, string name, Action<CSharpWriter> emit, string outputDir, GeneratedFiles files)
    {
        if(!used)
        {
            return;
        }

        var writer = new CSharpWriter();
        emit(writer);

        files.Add(Path.Combine(outputDir, name), writer.ToString());
    }
}