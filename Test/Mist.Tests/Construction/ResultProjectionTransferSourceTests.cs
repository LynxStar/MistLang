using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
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

    [Theory]
    [InlineData("AsSuccess", MistAssemblyKind.Standard, true)]
    [InlineData("AsFailure", MistAssemblyKind.Standard, true)]
    [InlineData("AsSuccess", MistAssemblyKind.Self, false)]
    [InlineData("AsFailure", MistAssemblyKind.Reference, false)]
    public void OnlyStandardsProjectionBlockAdmitsAnOwnedPayloadForItsParameter(string name, MistAssemblyKind kind, bool admitted)
    {
        var shapes = new OwnedTypeArgumentShapes();
        var (parameter, _) = Projection(new MistAssembly("Probe", kind), name);

        var refusal = OwnedTypeArguments.Slot(new TypeArgumentClosing(parameter, shapes.Token, Node(), TypeSubstitution.Empty), shapes.Token, shapes.Clones);

        Assert.Equal(admitted, ResultTransfers.Projects(parameter));
        Assert.Equal(admitted ? null : "MIST0536", refusal?.Descriptor.Number.Value);
    }

    [Fact]
    public void AStandardBlockWithAnotherMethodIsNoProjectionBlock()
    {
        var (parameter, block) = Projection(standard, "AsSuccess");
        Assert.True(ResultTransfers.Projects(parameter));
        block.MethodsList.Add(new Method("Describe", parameter, [], default) { DeclaringBlock = block, Scope = new MethodScope(block.Scope) });

        Assert.False(ResultTransfers.Projects(parameter));
    }

    [Theory]
    [InlineData("AsSuccess", MistAssemblyKind.Standard)]
    [InlineData("AsFailure", MistAssemblyKind.Standard)]
    [InlineData("AsSuccess", MistAssemblyKind.Self)]
    public void AConvertedProjectionConstructsTheResultFromTheReceiverOnlyForStandard(string name, MistAssemblyKind kind)
    {
        var selected = name == "AsSuccess" ? ResultCase.Success : ResultCase.Failure;
        var shapes = new ResultModel();
        var payload = new ClassType("Resource", "Probe", null, null, null);
        var receiver = new LocalReferenceExpression(Node(), new LocalVariable("resource", payload));
        var (_, block) = Projection(kind == MistAssemblyKind.Standard ? standard : new MistAssembly("Probe", kind), name);
        var declaration = block.MethodsList[0];
        var method = new Method(name, new ConstructedType((ClassType)((ConstructedType)declaration.ReturnType).Definition, [payload]), [], default)
        {
            DeclaringBlock = block,
            Scope = declaration.Scope,
        };
        var result = selected == ResultCase.Success ? shapes.Result(payload, shapes.Text) : shapes.Result(shapes.Text, payload);

        var constructed = Assert.IsType<ResultConstructionExpression>(ImplicitConversions.At(Call(receiver, method), result, shapes.Built.Interner));

        Assert.Equal(selected, constructed.Case);
        if(kind == MistAssemblyKind.Standard)
        {
            Assert.Same(receiver, constructed.Payload);
        }
        else
        {
            Assert.Equal("Payload", Assert.IsType<MemberAccessExpression>(constructed.Payload).MemberName);
        }
    }

    private (TypeParameter Parameter, ExtensionBlock Block) Projection(MistAssembly assembly, string name)
    {
        var block = Extension(assembly);
        var parameter = new TypeParameter("T", 0, block.Scope, null);
        block.TypeParametersList.Add(parameter);
        block.ResolvedReceiverType = parameter;
        var definition = ProjectionDefinition(name == "AsSuccess" ? "ResultSuccess<>" : "ResultFailure<>");
        definition.FieldsList.Add(new Field("Payload", definition.TypeParametersList[0], default, default));
        block.MethodsList.Add(new Method(name, new ConstructedType(definition, [parameter]), [], default)
        {
            DeclaringBlock = block,
            Scope = new MethodScope(block.Scope),
        });
        return (parameter, block);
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