using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ResultProjectionTransferSourceTests
{
    private readonly Model model = new();
    private readonly MistAssembly standard = new(MistAssembly.StandardName, MistAssemblyKind.Standard);

    [Theory]
    [InlineData("AsSuccess", "ResultSuccess<>")]
    [InlineData("AsFailure", "ResultFailure<>")]
    public void StandardProjectionTransfersTheOriginalReceiver(string name, string projectionName)
    {
        var block = Extension(standard);
        var parameter = new TypeParameter("T", 0, block.Scope, null);
        block.TypeParametersList.Add(parameter);
        block.ResolvedReceiverType = parameter;

        var payload = new ClassType("Resource", "Probe", null, null, null);
        var receiver = new LocalReferenceExpression(Node(), new LocalVariable("resource", payload));
        var definition = ProjectionDefinition(projectionName);
        var methodScope = new MethodScope(block.Scope);
        var declaration = new Method(name, new ConstructedType(definition, [parameter]), [], default)
        {
            DeclaringBlock = block,
            Scope = methodScope,
        };
        block.MethodsList.Add(declaration);
        var method = new Method(name, new ConstructedType(definition, [payload]), [], default)
        {
            DeclaringBlock = block,
            ClosedBlock = block,
            SourceDeclaration = declaration,
            Scope = methodScope,
        };

        Assert.Same(receiver, ResultTransfers.Source(Call(receiver, method)));
    }

    [Theory]
    [InlineData("AsSuccess", "ResultSuccess<>", MistAssemblyKind.Self)]
    [InlineData("AsFailure", "ResultFailure<>", MistAssemblyKind.Reference)]
    public void SameNamedExtensionOutsideStandardAssemblyDoesNotTransferItsReceiver(string name, string projectionName, MistAssemblyKind kind)
    {
        var block = Extension(new MistAssembly("Probe", kind));
        var input = new ClassType("Request", "Probe", null, null, null);
        block.ResolvedReceiverType = input;
        var receiver = new LocalReferenceExpression(Node(), new LocalVariable("request", input));
        var output = new ClassType("Response", "Probe", null, null, null);
        var argument = new LocalReferenceExpression(Node(), new LocalVariable("response", output));
        var method = new Method(name, new ConstructedType(ProjectionDefinition(projectionName), [output]), [new Parameter("response", output)], default)
        {
            DeclaringBlock = block,
            Scope = new MethodScope(block.Scope),
        };
        block.MethodsList.Add(method);

        Assert.Null(ResultTransfers.Source(Call(receiver, method, argument)));
    }

    private ExtensionBlock Extension(MistAssembly assembly)
    {
        var diagnostics = new DiagnosticBag();
        var assemblyScope = new AssemblyScope(new ProgramScope(model), assembly, model, diagnostics);
        var fileScope = new FileScope(assemblyScope, model, diagnostics);
        var namespaceScope = new NamespaceScope(fileScope, "Standard", model);
        return new ExtensionBlock("payload", "Standard", new ExtensionScope(namespaceScope), null);
    }

    private ClassType ProjectionDefinition(string name)
    {
        var definition = new ClassType(name, "Standard", null, null, null) { Assembly = standard };
        definition.TypeParametersList.Add(new TypeParameter("T", 0, definition.Scope, definition));
        return definition;
    }

    private static InvocationExpression Call(Expression receiver, Method method, params Expression[] arguments)
    {
        var access = new MemberAccessExpression(Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(Node(), access, arguments, method.ReturnType, method, method.ParametersList.ConvertAll(parameter => parameter.Type));
    }
}