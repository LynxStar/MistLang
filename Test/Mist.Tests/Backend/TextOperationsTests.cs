using System.Globalization;
using Mist.Backends.CSharpTranspiler.Runtime;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class TextOperationsTests
{
    [Fact]
    public void FormattingDefaultsOnlyAnAbsentProvider()
    {
        var provider = new NumberFormatInfo();
        Assert.Same(provider, TextOperations.Provider(provider));
        Assert.Same(CultureInfo.InvariantCulture, TextOperations.Provider(null));
    }

    [Fact]
    public void SequenceFormattingKeepsAnEmptyPositionForAbsenceAndRestoresTheCallersCulture()
    {
        var saved = CultureInfo.CurrentCulture;
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberDecimalSeparator = ",";
        try
        {
            CultureInfo.CurrentCulture = culture;
            Assert.Equal(["1.5", ""], TextOperations.Strings<decimal?>([1.5m, null]));
            Assert.Same(culture, CultureInfo.CurrentCulture);
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }
}