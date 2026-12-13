using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Naming;

[Trait("Tier", "2")]
public sealed class ShortestTypeNameEmissionTests
{
    private static readonly MistAssembly Source = new("app", MistAssemblyKind.Self);

    [Fact]
    public void ALocalNamedLikeTheProjectLeavesItsTypeWrittenBare()
    {
        var type = new ClassType("W", "app", null, null, null) { Assembly = Source };
        var statements = $"using System;\nusing app;\n\nint app = 4;\nConsole.WriteLine({Deferred(type)}.Twice(app));\n";
        var text = statements + "\nnamespace app\n{\n    public class W { }\n}\n";

        var resolved = NameResolution.Resolve([new GeneratedSource("Program.cs", text, [type], (0, statements.Length))], new NamespaceIndex());

        Assert.Contains("Console.WriteLine(W.Twice(app));", resolved[0]);
    }

    [Theory]
    [InlineData("", "Func<int, int>")]
    [InlineData("int Func = 3;", "System.Func<int, int>")]
    [InlineData("int Func = 3;\nint System = 1;", "global::System.Func<int, int>")]
    public void AFunctionTypeTakesTheNextLongerNameWhereALocalHidesTheShorter(string locals, string expected)
    {
        var integer = new HandBuiltModel().Type("Int32");
        IMistType function = new FunctionType([integer], integer);
        var statements = $"using System;\n{locals}\n{Deferred(function)} twice = (int v) => v * 2;\n";

        var resolved = NameResolution.Resolve([new GeneratedSource("Program.cs", statements, [], (0, statements.Length))], new NamespaceIndex());

        Assert.Contains($"{expected} twice", resolved[0]);
    }

    private static string Deferred(IMistType type)
    {
        using(TypeNames.Defer())
        {
            return TypeNameEmitter.Emit(type);
        }
    }
}