using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Naming;

[Trait("Tier", "2")]
public sealed class AdaptedCallNameEmissionTests
{
    private const string Runtime = "Mist.Backends.CSharpTranspiler.Runtime";

    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("App", "", "", "System.StringComparison.InvariantCulture")]
    [InlineData("App.System", "", "", "global::System.StringComparison.InvariantCulture")]
    [InlineData("App", "public class System { }", "", "global::System.StringComparison.InvariantCulture")]
    [InlineData("App", "", "int System = 1;", "global::System.StringComparison.InvariantCulture")]
    public void ADefaultComparisonNamesTheClrType(string enclosing, string type, string local, string expected)
    {
        var method = Intrinsic("StartsWith", built.Type("String"), built.Type("Boolean"), built.Type("String"));

        AssertResolved(enclosing, type, local, $"text.StartsWith(value, {expected})",
            () => TextCalls.Rewrite(method, "text", ["value"], false));
    }

    [Theory]
    [InlineData("App", "", "", "MistText")]
    [InlineData("App.MistText", "", "", "global::MistText")]
    [InlineData("App", "public class MistText { }", "", "global::MistText")]
    [InlineData("App", "", "int MistText = 1;", "global::MistText")]
    public void ATextSearchNamesTheEmittedHelper(string enclosing, string type, string local, string expected)
    {
        var method = Intrinsic("IndexOf", built.Type("String"), Optional(built.Type("Int32")), built.Type("Char"));

        AssertResolved(enclosing, type, local, $"{expected}.Index(text.IndexOf(value))",
            () => TextCalls.Rewrite(method, "text", ["value"], false));
    }

    [Theory]
    [InlineData("App", "", "", "")]
    [InlineData("Acme.Mist", "", "", "global::")]
    [InlineData("App", "public class Mist { }", "", "global::")]
    [InlineData("App", "", "int Mist = 1;", "global::")]
    public void ACapabilityAdapterNamesItsRuntime(string enclosing, string type, string local, string qualifier)
    {
        var number = built.Type("Int32");
        var parse = Intrinsic("Parse", number, Optional(number), Optional(built.Type("String")), isStatic: true);
        var (find, receiver) = Find(number);

        AssertResolved(enclosing, type, local, $"{qualifier}{Runtime}.NumericParsing.ParseInt32(value)",
            () => CapabilityAdapters.Rewrite(parse, null, null, ["value"]));
        AssertResolved(enclosing, type, local, $"((int?){qualifier}{Runtime}.ArrayOperations.Find(values, value))",
            () => CapabilityAdapters.Rewrite(find, "values", receiver, ["value"]));
    }

    [Theory]
    [InlineData("App", "", "", "Standard.Void")]
    [InlineData("App.Standard", "", "", "global::Standard.Void")]
    [InlineData("App", "public class Standard { }", "", "global::Standard.Void")]
    [InlineData("App", "", "int Standard = 1;", "global::Standard.Void")]
    public void AnAbsentVoidElementNamesTheUnit(string enclosing, string type, string local, string expected)
    {
        var (find, receiver) = Find(built.Type("Void"));

        AssertResolved(enclosing, type, local, $"?? {expected}.Instance))",
            () => CapabilityAdapters.Rewrite(find, "values", receiver, ["value"]));
    }

    [Theory]
    [InlineData("App", "", "", "System.Array")]
    [InlineData("App.System", "", "", "global::System.Array")]
    [InlineData("App", "public class System { }", "", "global::System.Array")]
    [InlineData("App", "", "int System = 1;", "global::System.Array")]
    public void AClonedArrayResultNamesTheClrArray(string enclosing, string type, string local, string expected)
    {
        var source = built.Type("String");
        source.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var clone = HandBuiltModel.Class("Label");
        clone.CloneSource = source;
        clone.Assembly = built.Model.AddSelfAssembly("Probe", isLibrary: true);
        var split = Intrinsic("Split", clone, new ConstructedType(built.Type("Array<,>"), [clone, built.Type("Int32")]), built.Type("Char"));

        AssertResolved(enclosing, type, local, $"=> {expected}.ConvertAll(Value.Split(p0),", () =>
        {
            var writer = new CSharpWriter();
            IntrinsicCloneEmitter.EmitMethod(split, writer, new DiagnosticBag());
            return writer.ToString();
        });
    }

    [Theory]
    [InlineData("ArrayOperations")]
    [InlineData("NumericParsing")]
    public void ARuntimeFileImportsInsideItsNamespaceSoNoProgramNameHidesAnImport(string name)
    {
        var source = CapabilityAdapters.RuntimeSource(name);

        var declaration = source.IndexOf($"namespace {Runtime};", StringComparison.Ordinal);
        Assert.InRange(declaration, 0, source.IndexOf("using ", StringComparison.Ordinal));
        Assert.DoesNotContain("using System", source);
        Assert.Contains($"internal static class {name}", source);
    }

    private static void AssertResolved(string enclosing, string type, string local, string expected, Func<string> emit)
    {
        using var deferral = TypeNames.Defer();
        var call = emit();
        var helpers = $"namespace {Runtime}\n{{\n    class ArrayOperations {{ }}\n    class NumericParsing {{ }}\n}}\n";
        var resolved = NameResolution.Resolve(
            [
                new GeneratedSource("Helpers.cs", $"class MistText {{ }}\n{helpers}namespace Standard {{ class Void {{ }} }}\n", []),
                new GeneratedSource("Program.cs", $"namespace {enclosing};\n\n{type}\n\nclass Program\n{{\n    void Main()\n    {{\n        {local}\n        {call}\n    }}\n}}\n", []),
            ],
            new NamespaceIndex());

        Assert.Contains(expected, resolved[1]);
    }

    private (Method Method, ConstructedType Receiver) Find(IMistType element)
    {
        var array = new ClassType("Array<,>", "Standard", null, null, null);
        var parameter = new TypeParameter("TValue", 0, new Scope(null), array);
        array.TypeParametersList.Add(parameter);
        var find = Intrinsic("Find", array, Optional(parameter), new FunctionType([parameter], built.Type("Boolean")));
        return (find, new ConstructedType(array, [element]));
    }

    private static Method Intrinsic(string name, ConcreteType owner, IMistType result, IMistType parameter, bool isStatic = false)
    {
        return new Method(name, result, [new Parameter("p0", parameter)], new MemberModifiers { IsIntrinsic = true, IsStatic = isStatic })
        { DeclaringType = owner };
    }

    private UnionType Optional(IMistType type)
    {
        return new UnionType([type, built.Type("Void")]);
    }
}