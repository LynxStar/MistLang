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
                    _ = optional.Value;
                    return ref System.Runtime.CompilerServices.Unsafe.AsRef(in System.Nullable.GetValueRefOrDefaultRef(ref optional));
                }
            }
            """, writer.ToString().Trim());
    }

    [Theory]
    [InlineData(true, true, false, "s.Checked().Item")]
    [InlineData(false, false, false, "s.Checked().Item")]
    [InlineData(false, true, false, "s.Place()")]
    [InlineData(false, true, true, "s.Borrow().Place()")]
    public void StoredLocationsUseTheFieldThatCanHoldThePayload(
        bool canSuspend, bool hasLoans, bool usesNativeStorage, string expected)
    {
        Assert.Equal(expected, NullableLocations.StoredValue("s", canSuspend, hasLoans, usesNativeStorage));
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