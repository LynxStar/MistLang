using Mist.Backends.CSharpTranspiler.Emitter;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class NullableLocationTests
{
    [Fact]
    public void AReferenceToNullableStorageChecksPresenceBeforeExposingTheLocation()
    {
        var writer = new CSharpWriter();

        NullableLocations.EmitRuntime(writer);

        Assert.Equal("""
            [System.Runtime.CompilerServices.CompilerGenerated]
            internal static class MistNullable
            {
                public static ref T Value<T>(ref T? optional) where T : struct
                {
                    return ref System.Runtime.CompilerServices.Unsafe.AsRef(in ReadonlyValue(in optional));
                }

                public static ref readonly T ReadonlyValue<T>(in T? optional) where T : struct
                {
                    _ = optional.Value;
                    return ref System.Nullable.GetValueRefOrDefaultRef(in optional);
                }
            }
            """, writer.ToString().Trim());
    }

    [Theory]
    [InlineData(true, true, false, false, "s.Checked().Item")]
    [InlineData(false, false, false, false, "s.Checked().Item")]
    [InlineData(false, true, false, false, "s.Place()")]
    [InlineData(false, true, true, false, "s.Borrow().Place()")]
    [InlineData(true, false, false, true, "s.Checked().Slot.Item")]
    [InlineData(false, false, false, true, "s.Checked().Slot.Item")]
    public void StoredLocationsUseTheFieldThatCanHoldThePayload(
        bool canSuspend, bool hasLoans, bool usesNativeStorage, bool sharesNativeStorage, string expected)
    {
        Assert.Equal(expected, NullableLocations.StoredValue("s", canSuspend, hasLoans, usesNativeStorage, sharesNativeStorage));
    }

    [Fact]
    public void SuspendedStorageExposesAFieldAndCopiesPlainReads()
    {
        var writer = new CSharpWriter();

        NullableLocations.EmitStorage(writer);

        var emitted = writer.ToString();
        Assert.Contains("public T Item = optional.GetValueOrDefault();", emitted, StringComparison.Ordinal);
        Assert.Contains("public T Value => Optional.Value;", emitted, StringComparison.Ordinal);
        Assert.Contains("    _ = Value;\n        return this;", emitted.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }
}