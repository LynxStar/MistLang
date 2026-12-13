using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Tests.Backend.Naming;

[Trait("Tier", "1")]
public sealed class SourceScannerTests
{
    private static readonly string Func = new TypeReference("System", "Func").Encoded();

    [Fact]
    public void DirectivesNamespacesAndDeclarationsAreRead()
    {
        var scan = SourceScanner.Scan("using System;\nusing @fixed.Core;\n\nnamespace app;\n\npublic class W<T> : Base\n{\n}\n\npublic sealed record class R(int Value);\n");

        Assert.Equal(["System", "fixed.Core"], scan.Usings);
        Assert.Equal([("app", "W"), ("app", "R")], scan.Declarations);
    }

    [Fact]
    public void AReferenceKnowsTheNamespaceBlockItSitsIn()
    {
        var scan = SourceScanner.Scan($"{Func} f;\nnamespace Alpha\n{{\n    class A {{ {Func} g; }}\n}}\nnamespace Beta\n{{\n    class B {{ {Func} h; }}\n}}\n");

        Assert.Equal(["", "Alpha", "Beta"], scan.References.Select(reference => reference.Namespace));
        Assert.All(scan.References, reference => Assert.True(reference.InCode));
    }

    [Fact]
    public void ATopLevelUsingStatementIsNotADirective()
    {
        var scan = SourceScanner.Scan("using System;\nusing var stream = Open();\nusing (var other = Open()) { }\n");

        Assert.Equal(["System"], scan.Usings);
        Assert.Contains("stream", Names(scan));
    }

    [Fact]
    public void ANamespaceLevelTypeAndItsConstructorsAreNotNamesInFrontOfIt()
    {
        var scan = SourceScanner.Scan("namespace app;\npublic class W\n{\n    public W() { }\n    public static implicit operator W(int v) => new W();\n    public class Inner { }\n    private int field;\n}\n");

        Assert.DoesNotContain("W", Names(scan));
        Assert.Contains("Inner", Names(scan));
        Assert.Contains("field", Names(scan));
    }

    [Fact]
    public void ALocalNamedLikeItsEnclosingTypeIsAName()
    {
        var scan = SourceScanner.Scan("namespace app;\npublic class W\n{\n    void M()\n    {\n        int W = 1;\n    }\n}\n");

        Assert.Contains("W", Names(scan));
    }

    [Fact]
    public void ARecordDeclaresItsSynthesizedMembers()
    {
        var scan = SourceScanner.Scan("public sealed record class R(int Value);\n");

        Assert.Contains("Value", Names(scan));
        Assert.Contains("EqualityContract", Names(scan));
        Assert.Contains("Deconstruct", Names(scan));
    }

    [Fact]
    public void MemberAccessStringsCommentsAndCharactersDeclareNothing()
    {
        var scan = SourceScanner.Scan("var a = x.Member;\nvar b = Qualifier.Other;\nvar c = \"Quoted\";\nvar d = @\"Verbatim \"\" Text\";\n// Commented\n/* Blocked */\nvar e = 'q';\nvar f = \"\"\"\nRaw\n\"\"\";\n");

        Assert.Equal(["a", "b", "c", "d", "e", "f"], Names(scan).Where(name => name != "var"));
    }

    [Fact]
    public void AnInterpolationHoleIsCodeAndItsTextIsNot()
    {
        const string text = "var s = $\"Text {{Braced}} {(o is int Declared ? Declared : 0),5:N2} more\";";
        var scan = SourceScanner.Scan(text);

        Assert.Contains("Declared", Names(scan));
        Assert.DoesNotContain("Text", Names(scan));
        Assert.DoesNotContain("Braced", Names(scan));
        var hole = Assert.Single(scan.Holes);
        Assert.Equal("(o is int Declared ? Declared : 0)", text[hole.Start..hole.End]);
    }

    [Theory]
    [InlineData("Packet<int, string>.Next(5)", "")]
    [InlineData("Packet<int, string, bool>.Next(5)", ",5")]
    [InlineData("Packet<Dictionary<int, Dictionary<string, int>>, (bool, int[,])>.Next(5)", ",5:N2")]
    [InlineData("Packet.Next<int, string>(5)", ":N2")]
    [InlineData("Packet<int, string>.Next(5) + Packet<string, int>.Next(6)", ",5")]
    [InlineData("a < Packet<int, string>.Next(5)", ",5")]
    [InlineData("Packet<int, string>.Next(5) < b", ":N2")]
    [InlineData("a < b", ",5")]
    public void AHoleEndsAfterItsExpression(string expression, string suffix)
    {
        var text = "$\"{" + expression + suffix + "}\"";

        var hole = Assert.Single(SourceScanner.Scan(text).Holes);

        Assert.Equal(expression, text[hole.Start..hole.End]);
    }

    [Fact]
    public void ARawInterpolationOpensAHoleOnlyAtItsDollarCount()
    {
        var text = "var r = $$\"\"\"Raw {{" + Func + ".Name}} {Single}\"\"\";";
        var scan = SourceScanner.Scan(text);

        Assert.DoesNotContain("Single", Names(scan));
        Assert.Equal(0, Assert.Single(scan.References).Hole);
        _ = Assert.Single(scan.Holes);
    }

    [Fact]
    public void AReferenceInStringTextIsNotInCode()
    {
        var scan = SourceScanner.Scan($"var s = \"{Func}\";\nvar t = $\"{{{Func}.Name}}\";\n");

        Assert.Equal([false, true], scan.References.Select(reference => reference.InCode));
        Assert.Equal(0, scan.References[1].Hole);
    }

    [Fact]
    public void EachNameBelongsToTheBlockItIsWrittenIn()
    {
        var scan = SourceScanner.Scan($"class C\n{{\n    void M()\n    {{\n        int First = 1;\n    }}\n    void N()\n    {{\n        {Func} f;\n    }}\n}}\n");

        var reference = Assert.Single(scan.References);
        var visible = scan.Names
            .Where(name => scan.Enclosing(reference.Block).Contains(name.Block))
            .Select(name => name.Name);

        Assert.Contains("N", visible);
        Assert.DoesNotContain("First", visible);
    }

    [Theory]
    [InlineData("x{0}")]
    [InlineData("{0}x")]
    [InlineData("a.{0}")]
    public void AReferenceGluedToAnotherTokenIsAnInternalError(string shape)
    {
        var text = "var v = " + string.Format(System.Globalization.CultureInfo.InvariantCulture, shape, Func) + ";";

        _ = Assert.Throws<InvalidOperationException>(() => SourceScanner.Scan(text));
    }

    private static List<string> Names(ScannedSource scan)
    {
        return [.. scan.Names.Select(name => name.Name)];
    }
}