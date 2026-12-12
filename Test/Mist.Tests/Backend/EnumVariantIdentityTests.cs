using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// AllFeaturesV2 witnesses the names but not the pairing <see cref="EnumEmitter"/> documents: nothing there
/// tells whether the conversion operator still matches on the value.
/// </summary>
[Trait("Tier", "1")]
public sealed class EnumVariantIdentityTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    private static string Emit(string enumName)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var type = new EnumType(enumName, "Probe", null, null, null) { Assembly = Source, UnderlyingType = integer };

        if(enumName == "Corner")
        {
            var discarding = HandBuiltModel.Struct("Discarding");
            discarding.Assembly = Source;
            var constructor = new Constructor("Discarding", discarding, [new Parameter("x", integer)], default)
            {
                DeclaringType = discarding,
                Body = HandBuiltModel.Block(),
            };
            discarding.ConstructorsList.Add(constructor);
            type.UnderlyingType = discarding;
            type.MembersList.Add(new EnumMember("First", false,
                new NewExpression(HandBuiltModel.Node(), discarding, [HandBuiltModel.Literal(integer, 1L)], constructor, [], [integer])));
            type.MembersList.Add(new EnumMember("Second", false,
                new NewExpression(HandBuiltModel.Node(), discarding, [HandBuiltModel.Literal(integer, 2L)], constructor, [], [integer])));
        }
        else
        {
            type.MembersList.Add(new EnumMember("Low", false, HandBuiltModel.Literal(integer, 1L)));
            type.MembersList.Add(new EnumMember("High", false, HandBuiltModel.Literal(integer, 2L)));
        }

        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        EnumEmitter.Emit(type, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    /// <summary>
    /// Sliced to the terminating fallback rather than to the next return, because the chain this is
    /// about is made OF returns.
    /// </summary>
    private static string Section(string emitted, string header, string terminator)
    {
        var start = emitted.IndexOf(header, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{header}' is not in the emitted enum:\n{emitted}");

        var end = emitted.IndexOf(terminator, start + header.Length, StringComparison.Ordinal);
        Assert.True(end >= 0, $"'{header}' does not reach '{terminator}':\n{emitted}");

        return emitted[start..end];
    }

    private static string ToStringBody(string emitted)
    {
        return Section(emitted, "public override string ToString()", "return Value.ToString(");
    }

    private static string ConversionBody(string emitted)
    {
        return Section(emitted, "public static explicit operator", "return null;");
    }

    [Theory]
    [InlineData("Corner", "First")]
    [InlineData("Corner", "Second")]
    [InlineData("Rank", "Low")]
    [InlineData("Rank", "High")]
    public void AVariantIsNamedByWhichSingletonItIs(string enumName, string variant)
    {
        Assert.Contains(
            $"ReferenceEquals(this, global::Probe.{enumName}.{variant})) return \"{variant}\";",
            ToStringBody(Emit(enumName)));
    }

    /// <summary>
    /// Two variants of Corner hold equal values, because Discarding keeps nothing it is constructed
    /// with. Reading the value to pick a name answers First for both, which is the whole defect this
    /// pins -- and it is invisible unless a base type throws its arguments away, since Mist otherwise
    /// refuses two variants with the same value outright.
    /// </summary>
    [Fact]
    public void NamingNeverConsultsTheValue()
    {
        Assert.DoesNotContain("Equals(Value,", ToStringBody(Emit("Corner")));
        Assert.DoesNotContain("Equals(Value,", ToStringBody(Emit("Rank")));
    }

    [Theory]
    [InlineData("Corner", "First")]
    [InlineData("Rank", "Low")]
    public void ConvertingFromTheUnderlyingTypeStillReadsTheValue(string enumName, string variant)
    {
        Assert.Contains(
            $"if(Equals(value, global::Probe.{enumName}.{variant}.Value)) return global::Probe.{enumName}.{variant};",
            ConversionBody(Emit(enumName)));
    }
}