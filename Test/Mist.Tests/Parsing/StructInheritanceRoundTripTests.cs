// Feature: struct-inheritance, Round-trip test for struct inheritance syntax
// **Validates: Requirements 8.1, 8.2, 8.3, 8.4, 8.5**

using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class StructInheritanceRoundTripTests
{
    private static void AssertRoundTrip(string source)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(source, "test.mist");

        var printed1 = MistPrettyPrinter.Print(ast1, source);
        Assert.False(string.IsNullOrWhiteSpace(printed1),
            $"Pretty printer produced empty output for source:\n{source}");

        var ast2 = ParsedSyntax.ParseFileOrFail(printed1, "test.mist");

        var printed2 = MistPrettyPrinter.Print(ast2, printed1);

        Assert.Equal(printed1, printed2);
    }

    [Theory]
    [InlineData("""
        struct Point {
            int X;
            int Y;
        }
        struct Point3D : Point {
            int Z;
        }
        """)]
    [InlineData("""
        abstract IComparable {
        }
        struct Point {
            int X;
            int Y;
        }
        struct Point3D : Point, IComparable {
            int Z;
        }
        """)]
    [InlineData("""
        struct Base<T> {
            T Value;
        }
        struct TypedPoint : Base<int> {
        }
        """)]
    [InlineData("""
        abstract IEquatable<T> {
        }
        struct Point {
            int X;
            int Y;
        }
        struct Point3D : Point, IEquatable<Point3D> {
            int Z;
        }
        """)]
    [InlineData("""
        struct Base<T> {
            T Value;
        }
        struct Derived<T> : Base<T> {
            T Extra;
        }
        """)]
    public void StructDeclaration_RoundTrips(string source)
    {
        AssertRoundTrip(source);
    }
}