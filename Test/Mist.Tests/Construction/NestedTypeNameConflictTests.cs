using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class NestedTypeNameConflictTests
{
    [Fact]
    public void AClassNamedLikeItsParentsParameterIsRefusedOnceAtItsOwnDeclaration()
    {
        var refusal = Assert.Single(Build(Class("Holder", 0, "T", Nested(Class("T", 30)))));

        Assert.Equal("MIST0700", refusal.Number.Value);
        Assert.Equal(31, refusal.Position().Start.Column);
        Assert.Contains("'T' of 'Holder'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEnumNamedLikeItsParentsParameterIsRefusedAtItsOwnDeclaration()
    {
        var enumeration = BindingFragments.At<EnumDeclarationNode>(40);
        enumeration.Name = BindingFragments.Token("T");

        var refusal = Assert.Single(Build(Class("Holder", 0, "T", new NestedEnumMemberMemberDeclarationNode { NestedEnum = enumeration })));

        Assert.Equal(("MIST0700", 41), (refusal.Number.Value, refusal.Position().Start.Column));
    }

    [Fact]
    public void AClassNamedLikeAnOuterAncestorsParameterShadowsIt()
    {
        Assert.Empty(Build(Class("Holder", 0, "T", Nested(Class("Middle", 30, parameter: null, Nested(Class("T", 60)))))));
    }

    private static IReadOnlyList<Diagnostic> Build(TypeBodyDeclarationNode body)
    {
        var model = new Model();
        var diagnostics = new DiagnosticBag();
        var context = new BuilderContext(model, diagnostics, NullAmbientTypeProvider.Instance);
        var self = model.AddSelfAssembly("Test");
        var file = new FileScope(context.ScopeFor(self), model, diagnostics);
        var unit = new CompilationUnitNode
        {
            Items = [new TypeItemTopLevelItemNode { TypeDeclaration = new BodyTypeTypeDeclarationNode { TypeBody = body } }],
        };
        var fileNamespace = Assert.IsType<string>(new NamespaceBuilder(context).Build(file, unit, new SourceText("", ""), "Probe", "/project"));

        _ = new TypeBuilder(context).Build(file, fileNamespace, unit, self);
        return diagnostics.ToImmutableArray();
    }

    private static TypeBodyDeclarationNode Class(string name, int offset, string? parameter = null, params MemberDeclarationNode[] members)
    {
        var body = BindingFragments.At<TypeBodyDeclarationNode>(offset);
        body.Name = BindingFragments.Token(name);
        body.Keyword = new ClassKeywordTypeKeywordNode();
        body.Members = [.. members];
        if(parameter is not null)
        {
            var node = BindingFragments.At<RegularTypeParameterTypeParameterNode>(offset + 1);
            node.Name = BindingFragments.Token(parameter);
            body.TypeParams = new TypeParameterListNode { TypeParameter = node, TypeParameters = [] };
        }

        return body;
    }

    private static NestedBodyTypeMemberMemberDeclarationNode Nested(TypeBodyDeclarationNode body)
    {
        return new NestedBodyTypeMemberMemberDeclarationNode { NestedBody = body };
    }
}