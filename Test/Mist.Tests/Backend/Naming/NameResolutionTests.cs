using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend.Naming;

[Trait("Tier", "2")]
public sealed class NameResolutionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    private static readonly string Func = new TypeReference("System", "Func").Encoded();

    [Fact]
    public void ALocalOfTheTopLevelStatementsHidesItsNameInEveryFile()
    {
        const string statements = "using System;\nint Func = 3;\n";
        var resolved = NameResolution.Resolve(
            [
                new GeneratedSource("Program.cs", statements, [], (0, statements.Length)),
                new GeneratedSource("C.cs", $"using System;\nnamespace app;\nclass C {{ {Func}<int> f; }}\n", []),
            ],
            new NamespaceIndex());

        Assert.Contains("System.Func<int> f;", resolved[1]);
    }

    [Fact]
    public void ALocalHidesOnlyInsideTheBlockThatDeclaresIt()
    {
        var resolved = Resolve($"using System;\nclass C\n{{\n    void M() {{ int Func = 1; }}\n    void N() {{ {Func}<int> f; }}\n    void O() {{ int Func = 1; {Func}<int> g; }}\n}}\n");

        Assert.Contains("void N() { Func<int> f; }", resolved);
        Assert.Contains("int Func = 1; System.Func<int> g;", resolved);
    }

    [Theory]
    [InlineData(true, "System.IO.File.ReadAllText")]
    [InlineData(false, "File.ReadAllText")]
    public void AMemberInheritedFromAClrBaseHidesItsName(bool inherits, string expected)
    {
        var controller = new ClassType("Controller", "Web", null, null, null) { Assembly = MistAssembly.Ambient };
        _ = controller.UnprojectedMemberNames.Add("File");
        var home = new ClassType("Home", "app", null, null, null) { Assembly = Source };
        if(inherits)
        {
            home.BaseType = controller;
        }

        var file = new TypeReference("System.IO", "File").Encoded();
        var resolved = NameResolution.Resolve(
            [new GeneratedSource("Home.cs", $"using System.IO;\nnamespace app;\nclass Home\n{{\n    void M() {{ {file}.ReadAllText(\"\"); }}\n}}\n", [home])],
            new NamespaceIndex());

        Assert.Contains(expected, resolved[0]);
    }

    [Fact]
    public void AMemberOfABaseInAnotherFileHidesItsNameAndItsSiblingsDoNot()
    {
        var baseType = new ClassType("Base", "app", null, null, null) { Assembly = Source };
        var derived = new ClassType("Derived", "app", null, null, null) { Assembly = Source, BaseType = baseType };
        var task = new TypeReference("System.Threading.Tasks", "Task").Encoded();

        var resolved = NameResolution.Resolve(
            [
                new GeneratedSource("Base.cs", "namespace app;\nclass Base { protected int Func; }\nclass Other { int Task; }\n", [baseType]),
                new GeneratedSource(
                    "Derived.cs",
                    $"using System;\nusing System.Threading.Tasks;\nnamespace app;\nclass Derived : Base {{ {Func}<int> f; {task} t; }}\n",
                    [derived]),
            ],
            new NamespaceIndex());

        Assert.Contains("System.Func<int> f; Task t;", resolved[1]);
    }

    [Fact]
    public void ATypeAnotherFileDeclaresInTheEnclosingNamespaceShadowsAnImport()
    {
        var resolved = NameResolution.Resolve(
            [
                new GeneratedSource("Func.cs", "namespace app;\npublic class Func { }\n", []),
                new GeneratedSource("C.cs", $"using System;\nnamespace app;\nclass C {{ {Func}<int> f; }}\n", []),
            ],
            new NamespaceIndex());

        Assert.Contains("System.Func<int> f;", resolved[1]);
    }

    [Theory]
    [InlineData("Other", "")]
    [InlineData("Probe", "global::")]
    public void NullableHelpersAreRootedOnlyWhenShadowed(string shadowNamespace, string prefix)
    {
        using var names = TypeNames.Defer();
        var resolved = NameResolution.Resolve(
            [
                new GeneratedSource("Shadows.cs", $$"""
                    namespace {{shadowNamespace}};
                    class MistNullable { }
                    class MistNullableStorage<T> { }
                    class MistSharedNullableStorage<T> { }
                    """, []),
                new GeneratedSource("Use.cs", $$"""
                    namespace Probe;
                    class Use
                    {
                        void Mutate(int? slot)
                        {
                            {{NullableLocations.Value("slot")}} = 1;
                            var stored = new {{NullableLocations.Storage("int")}}(slot);
                            var shared = new {{NullableLocations.SharedStorage("int")}}(slot);
                        }
                    }
                    """, []),
            ],
            new NamespaceIndex());

        Assert.Contains($"({prefix}MistNullable.Value(ref slot)) = 1;", resolved[1]);
        Assert.Contains($"new {prefix}MistNullableStorage<int>(slot);", resolved[1]);
        Assert.Contains($"new {prefix}MistSharedNullableStorage<int>(slot);", resolved[1]);
    }

    [Theory]
    [InlineData("Other", "")]
    [InlineData("Probe", "global::")]
    public void ReceiverStorageIsRootedOnlyWhenShadowed(string shadowNamespace, string prefix)
    {
        using var names = TypeNames.Defer();
        var type = new ClassType("Cell", "Probe", null, null, null) { Assembly = Source };
        var resolved = NameResolution.Resolve(
            [
                new GeneratedSource("Runtime.cs", "internal class MistǀReceiver<T> { }", []),
                new GeneratedSource("Shadow.cs", $"namespace {shadowNamespace}; class MistǀReceiver<T> {{ }}", []),
                new GeneratedSource("Use.cs", $"namespace Probe; class Use {{ {CapturedReceivers.BoxType(type)} storage; }}", []),
            ],
            new NamespaceIndex());

        Assert.Contains($"{prefix}MistǀReceiver<Cell> storage;", resolved[2]);
    }

    [Fact]
    public void AHoleWhoseNameNeedsTheGlobalAliasIsParenthesized()
    {
        var math = new TypeReference("System", "Math").Encoded();

        var resolved = Resolve($"using System;\nint System = 1;\nint Math = 2;\nvar s = $\"{{{math}.Abs(-1),3}} and {{{math}.Abs(-2)}}\";\nvar t = $\"{{{Func}<int>.Equals(null, null)}}\";\n");

        Assert.Contains("$\"{(global::System.Math.Abs(-1)),3} and {(global::System.Math.Abs(-2))}\"", resolved);
        Assert.Contains("$\"{Func<int>.Equals(null, null)}\"", resolved);
    }

    [Theory]
    [InlineData("int System = 1; int Func = 2;", "(global::System.Func<int, string>.Equals(null, null))")]
    [InlineData("int Func = 2;", "System.Func<int, string>.Equals(null, null)")]
    [InlineData("", "Func<int, string>.Equals(null, null)")]
    public void AGenericCallInAHoleUsesTheShortestNameThatBinds(string locals, string expected)
    {
        var resolved = Resolve($"using System;\n{locals}\nvar s = $\"{{{Func}<int, string>.Equals(null, null),3}}\";");

        Assert.Contains("$\"{" + expected + ",3}\"", resolved);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",8")]
    [InlineData(":D2")]
    [InlineData(",8:D2")]
    public void GenericArgumentsStayInsideTheParenthesizedExpression(string suffix)
    {
        var packet = new TypeReference("Probe", "Packet").Encoded();

        var resolved = Resolve($"using Probe;\nint Packet = 2;\nint Probe = 3;\nvar s = $\"{{{packet}<int, string>.Next(4){suffix}}}\";\n");

        Assert.Contains($"$\"{{(global::Probe.Packet<int, string>.Next(4)){suffix}}}\"", resolved);
    }

    [Fact]
    public void NestedTypeArgumentsKeepTheirNamesAndCommasInsideTheHole()
    {
        var packet = new TypeReference("Probe", "Packet").Encoded();
        var box = new TypeReference("Probe", "Box").Encoded();

        var resolved = Resolve($"using Probe;\nint Packet = 2;\nint Probe = 3;\nvar s = $\"{{{packet}<int, {box}<(string, int[,]), bool>>.Next(4),8}}\";\n");

        Assert.Contains("$\"{(global::Probe.Packet<int, Box<(string, int[,]), bool>>.Next(4)),8}\"", resolved);
    }

    [Fact]
    public void AComparisonLeavesTheAlignmentAndFormatOutsideTheParentheses()
    {
        var packet = new TypeReference("Probe", "Packet").Encoded();

        var resolved = Resolve($"using Probe;\nint Packet = 2;\nint Probe = 3;\nvar s = $\"{{{packet}.Value < limit,8:>0}}\";\n");

        Assert.Contains("$\"{(global::Probe.Packet.Value < limit),8:>0}\"", resolved);
    }

    [Fact]
    public void AReferenceInStringTextIsWrittenInFull()
    {
        var resolved = Resolve($"using System;\nvar s = \"{Func}\";\n");

        Assert.Contains("\"System.Func\"", resolved);
    }

    private static string Resolve(string text)
    {
        return NameResolution.Resolve([new GeneratedSource("File.cs", text, [])], new NamespaceIndex())[0];
    }
}