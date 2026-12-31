using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// Each member builder that names a member checks
/// <see cref="ProgramModelDiagnostics.MemberNameMatchesEnclosingType"/>, so each is driven here with the
/// member it builds. An extension block is not the type its members belong to, and the comparison is
/// ordinal.
/// </summary>
[Trait("Tier", "2")]
public sealed class MemberNameConstructionTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("field")]
    [InlineData("expression property")]
    [InlineData("block property")]
    [InlineData("method")]
    public void AMemberNamedAfterItsTypeIsRefusedOnceAtItAndStillRecorded(string kind)
    {
        var holder = BuildInClass(kind, "Holder");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0344", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(kind == "field" ? 16 : 1, diagnostic.Position().Start.Column);
        Assert.Equal(new NameValue("Holder"), Assert.Single(diagnostic.Arguments));
        Assert.Equal("A member cannot have the same name as its enclosing type 'Holder'. Rename the member.", diagnostic.Message);
        Assert.Equal(["Holder"], MemberNames(holder));
    }

    [Theory]
    [InlineData("field")]
    [InlineData("expression property")]
    [InlineData("block property")]
    [InlineData("method")]
    public void AMemberNamedAfterItsTypeInAnotherCaseIsAdmitted(string kind)
    {
        var holder = BuildInClass(kind, "holder");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(["holder"], MemberNames(holder));
    }

    [Theory]
    [InlineData("expression property")]
    [InlineData("method")]
    public void AnExtensionMemberNamedAfterItsReceiverTypeIsAdmitted(string kind)
    {
        var block = ExceptionExtension();

        switch(kind)
        {
            case "method":
                BuildMethod(Method("Exception"), block);
                break;
            default:
                BuildProperty(ExpressionProperty("Exception"), block);
                break;
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(["Exception"], block.MethodsList.Select(method => method.Name).Concat(block.PropertiesList.Select(property => property.Name)));
    }

    private ClassType BuildInClass(string kind, string name)
    {
        switch(kind)
        {
            case "field":
                var declaration = ParsedSyntax.Parse($"class Holder {{ Int32 {name}; }}", MistParser.WithPositions.ParseTypeDeclaration);
                var withField = new ClassType("Holder", "Probe", f.Types, null, declaration);
                new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(withField);
                return withField;

            case "expression property":
                var withExpression = Class();
                BuildProperty(ExpressionProperty(name), withExpression);
                return withExpression;

            case "block property":
                var withBlock = Class();
                BuildProperty(BlockProperty(name), withBlock);
                return withBlock;

            case "method":
                var withMethod = Class();
                BuildMethod(Method(name), withMethod);
                return withMethod;

            default:
                throw new ArgumentException("Unknown member kind", nameof(kind));
        }
    }

    private static IEnumerable<string> MemberNames(ClassType holder)
    {
        return holder.FieldsList.Select(field => field.Name)
            .Concat(holder.PropertiesList.Select(property => property.Name))
            .Concat(holder.MethodsList.Select(method => method.Name));
    }

    private void BuildMethod(MethodDeclarationNode declaration, IMethodHost host)
    {
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        new MethodBuilder(f.Builder, resolver, new DelegateResolver(f.Builder, parameters, resolver), new ConstraintResolver(f.Builder, resolver))
            .Resolve(declaration, host);
    }

    private void BuildProperty(PropertyDeclarationNode declaration, IMethodHost host)
    {
        new PropertyBuilder(f.Builder, f.Builder.Resolver, new AccessorBuilder(f.Builder)).Resolve(declaration, host);
    }

    private ClassType Class()
    {
        return new ClassType("Holder", "Probe", f.Types, null, null);
    }

    private ExtensionBlock ExceptionExtension()
    {
        var assembly = new AssemblyScope(new ProgramScope(f.Built.Model), new MistAssembly("Owner", MistAssemblyKind.Self), f.Built.Model, new DiagnosticBag());
        var file = new FileScope(assembly, f.Built.Model, new DiagnosticBag());
        file.DeclareTopLevelType("Int32", f.Built.Type("Int32"));
        return new ExtensionBlock("self", "Probe", new ExtensionScope(file), null)
        {
            ResolvedReceiverType = new ClassType("Exception", "System", null, null, null),
        };
    }

    private static PropertyDeclarationNode ExpressionProperty(string name)
    {
        return ParsedSyntax.Parse($"public Int32 {name} => value;", MistParser.WithPositions.ParsePropertyDeclaration);
    }

    private static PropertyDeclarationNode BlockProperty(string name)
    {
        return ParsedSyntax.Parse($"public Int32 {name} {{ get; }}", MistParser.WithPositions.ParsePropertyDeclaration);
    }

    private static MethodDeclarationNode Method(string name)
    {
        return ParsedSyntax.Parse($"public Int32 {name}() {{ }}", MistParser.WithPositions.ParseMethodDeclaration);
    }
}