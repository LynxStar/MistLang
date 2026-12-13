using Mist.Backends.CSharpTranspiler.Lowering;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The runtime support files a program's bodies asked for, written after the bodies because only
/// writing them discovers which are needed.
/// </summary>
internal static class RuntimeFiles
{
    public static void Emit(string outputDir, List<string> emittedFiles)
    {
        Write(ContextLowering.Used(), "__Context.g.cs", ContextLowering.Emit, outputDir, emittedFiles);
        Write(BorrowMarker.Used, "__Borrow.g.cs", BorrowMarker.Emit, outputDir, emittedFiles);
        Write(IndexerLocations.Used, "__IndexLocation.g.cs", IndexerLocations.EmitRuntime, outputDir, emittedFiles);
        Write(NullableLocations.Used, "__Nullable.g.cs", NullableLocations.EmitRuntime, outputDir, emittedFiles);
        Write(NullableLocations.StorageUsed, "__NullableStorage.g.cs", NullableLocations.EmitStorage, outputDir, emittedFiles);
        Write(NullableLocations.SharedStorageUsed, "__SharedNullableStorage.g.cs", SharedNullableStorage.Emit, outputDir, emittedFiles);
        Write(LifetimeLowering.Used(), "__Ownership.g.cs", LifetimeLowering.Emit, outputDir, emittedFiles);
        Write(ArrayLowering.Used() || ArrayEnumeration.Used(), "__Array.g.cs", EmitArrays, outputDir, emittedFiles);
        Write(StaticHolders.Used(), "__Statics.g.cs", StaticHolders.Emit, outputDir, emittedFiles);
        Write(ClosingWitnesses.Used(), "__Closings.g.cs", ClosingWitnesses.Emit, outputDir, emittedFiles);
        Write(TaskCombinators.Used(), "__Tasks.g.cs", TaskCombinators.Emit, outputDir, emittedFiles);
        Write(InvariantCulture.Used(), "__Invariant.g.cs", InvariantCulture.Emit, outputDir, emittedFiles);
        Write(ExchangeLowering.Used(), "__Exchange.g.cs", ExchangeLowering.Emit, outputDir, emittedFiles);
        Write(CapturedReceivers.Used, "__Receivers.g.cs", CapturedReceivers.EmitRuntime, outputDir, emittedFiles);

        using(TypeNameEmitter.Oblivious())
        {
            Write(StorageStamping.Used(), "__Stamping.g.cs", StorageStamping.Emit, outputDir, emittedFiles);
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

    private static void Write(bool used, string name, Action<CSharpWriter> emit, string outputDir, List<string> emittedFiles)
    {
        if(!used)
        {
            return;
        }

        var writer = new CSharpWriter();
        emit(writer);

        var path = Path.Combine(outputDir, name);
        File.WriteAllText(path, writer.ToString());
        emittedFiles.Add(path);
    }
}