using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class IntrinsicCallsDecisionTests
{
    private static readonly MemberModifiers Instance = new() { Accessibility = Accessibility.Public, IsIntrinsic = true };

    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("Catch", true)]
    [InlineData("CatchDecimal", true)]
    [InlineData("Rethrow", false)]
    public void AStandardExceptionCatchIsRespelledThoughNoIntrinsicTypeDeclaresIt(string name, bool respelled)
    {
        var scope = new AssemblyScope(
            new ProgramScope(model.Model), new MistAssembly("Standard", MistAssemblyKind.Standard), model.Model, new DiagnosticBag());
        var block = new ExtensionBlock("self", "Standard", scope, null)
        {
            ResolvedReceiverType = new ClassType("Exception", "System", null, null, null),
        };
        var method = new Method(name, model.Type("Int32"), [], Instance with { IsStatic = true }) { DeclaringBlock = block };

        Assert.Equal(respelled, IntrinsicCalls.Respells(method));
    }

    [Theory]
    [InlineData("Pattern", "Standard", "Regex", true)]
    [InlineData("Pattern", "App", "Template", false)]
    [InlineData("Options", "Standard", "Regex", false)]
    public void OnlyARegexsPatternIsReadAsItsText(string property, string namespaceName, string typeName, bool respelled)
    {
        var type = new ClassType(typeName, namespaceName, new Scope(null), null, null);

        Assert.Equal(respelled, IntrinsicCalls.RespellsProperty(property, type));
    }

    [Fact]
    public void ACaseMappingThroughAConditionalAccessStaysConditional()
    {
        var text = model.Type("String");
        var upper = new Method("ToUpper", text, [], Instance) { DeclaringType = text };

        Assert.Equal("s?.ToUpperInvariant()", IntrinsicCalls.Rewrite(upper, "s", Optional(text), [], conditional: true));
    }

    [Fact]
    public void ASortThroughAConditionalAccessStaysConditionalAndOrdersTextInvariantly()
    {
        var list = new ClassType("List<>", "Standard", new Scope(null), null, null);
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        var sort = new Method("Sort", model.Type("Void"), [], Instance) { DeclaringType = list };
        var words = model.Interner.GetOrCreateConstructedType(list, [model.Type("String")]);

        Assert.Equal(
            "words?.Sort(System.StringComparer.InvariantCulture)",
            IntrinsicCalls.Rewrite(sort, "words", Optional(words), [], conditional: true));
    }

    private UnionType Optional(IMistType present)
    {
        return new UnionType([present, model.Type("Void")]);
    }
}