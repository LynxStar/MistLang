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
        Write(PackedEmitter.Used, "__Packed.g.cs", PackedRuntime.Emit, outputDir, files);
        Write(ContextLowering.Used(), "__Context.g.cs", ContextLowering.Emit, outputDir, files);
        Write(BorrowMarker.Used, "__Borrow.g.cs", BorrowMarker.Emit, outputDir, files);
        Write(IndexerLocations.Used, "__IndexLocation.g.cs", IndexerLocations.EmitRuntime, outputDir, files);
        Write(InitializerConstructors.Used, "__InitializerConstructors.g.cs", InitializerConstructors.Emit, outputDir, files);
        Write(InitializerWrites.Used, "__InitializerWrites.g.cs", InitializerWrites.Emit, outputDir, files);
        Write(BorrowedCarrier.UsesOptional, "__OptionalLoan.g.cs", BorrowedCarrier.EmitOptional, outputDir, files);
        Write(GenericReadonlyLoan.Used, "__GenericReadonlyLoan.g.cs", GenericReadonlyLoan.Emit, outputDir, files);
        Write(NullableLocations.Used, "__Nullable.g.cs", NullableLocations.EmitRuntime, outputDir, files);
        Write(NullableLocations.StorageUsed, "__NullableStorage.g.cs", NullableLocations.EmitStorage, outputDir, files);
        Write(NullableLocations.SharedStorageUsed, "__SharedNullableStorage.g.cs", SharedNullableStorage.Emit, outputDir, files);
        Write(LifetimeLowering.Used(), "__Ownership.g.cs", LifetimeLowering.Emit, outputDir, files);
        Write(AsyncLoanRuntime.Used, "__AsyncLoan.g.cs", AsyncLoanRuntime.Emit, outputDir, files);
        Write(ArrayLowering.Used() || ArrayEnumeration.Used(), "__Array.g.cs", EmitArrays, outputDir, files);
        Write(SlotAnchors.Used, "__SlotAnchors.g.cs", SlotAnchors.Emit, outputDir, files);
        Write(StaticHolders.Used(), "__Statics.g.cs", StaticHolders.Emit, outputDir, files);
        Write(ClosingWitnesses.Used(), "__Closings.g.cs", ClosingWitnesses.Emit, outputDir, files);
        Write(TaskCombinators.Used(), "__Tasks.g.cs", TaskCombinators.Emit, outputDir, files);
        Write(InvariantCulture.Used(), "__Invariant.g.cs", InvariantCulture.Emit, outputDir, files);
        Write(ClrExceptionKeys.Used(), "__ClrExceptions.g.cs", ClrExceptionKeys.Emit, outputDir, files);
        Write(ConstructionLowering.Used, "__Construction.g.cs", ConstructionLowering.Emit, outputDir, files);
        Write(ExchangeLowering.Used(), "__Exchange.g.cs", ExchangeLowering.Emit, outputDir, files);
        Write(StoredLists.Used, "__List.g.cs", StoredLists.Emit, outputDir, files);
        Write(UnknownClosings.Used, "__UnknownClosings.g.cs", UnknownClosings.Emit, outputDir, files);
        Write(UnknownReturns.Used, "__UnknownReturns.g.cs", UnknownReturns.Emit, outputDir, files);
        Write(UnknownPlaceRelays.Used, "__UnknownPlaces.g.cs", UnknownPlaceRelays.Emit, outputDir, files);
        Write(UnknownEntries.Used, "__UnknownEntries.g.cs", UnknownEntries.Emit, outputDir, files);
        Write(FlagChanges.Used(), "__Flags.g.cs", FlagChanges.Emit, outputDir, files);
        Write(ClrOutEnums.Used(), "__EnumOut.g.cs", ClrOutEnums.Emit, outputDir, files);
        Write(EnumObjects.Used(), "__Enums.g.cs", EnumObjects.Emit, outputDir, files);
        Write(HeldUnions.Used, "__UnionPayloads.g.cs", HeldUnions.Emit, outputDir, files);
        Write(CapturedReceivers.Used, "__Receivers.g.cs", CapturedReceivers.EmitRuntime, outputDir, files);

        using(TypeNameEmitter.Oblivious())
        {
            Write(StorageStamping.Used(), "__Stamping.g.cs", StorageStamping.Emit, outputDir, files);
            Write(ZeroedFactories.Used, "__Factories.g.cs", ZeroedFactories.Emit, outputDir, files);
            Write(HeldFactories.Used, "__HeldFactories.g.cs", HeldFactories.Emit, outputDir, files);
            Write(ConstructorConstraintInterfaces.Used(), "__ConstructorConstraints.g.cs", ConstructorConstraintInterfaces.Emit, outputDir, files);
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