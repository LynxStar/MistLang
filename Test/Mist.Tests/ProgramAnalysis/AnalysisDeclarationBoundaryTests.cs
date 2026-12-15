using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class AnalysisDeclarationBoundaryTests
{
    [Fact]
    public void CloneBoundaryIncludesBothDeclarationTreesWithoutAdmittingUnrelatedSyntax()
    {
        var sourceFile = new SourceText("source.mist", "class Tiger {}");
        var keyword = At<ClassKeywordTypeKeywordNode>(sourceFile, 0, 5);
        var declaration = At<BodyTypeTypeDeclarationNode>(sourceFile, 0, 14);
        declaration.TypeBody = At<TypeBodyDeclarationNode>(sourceFile, 0, 14);
        declaration.TypeBody.Keyword = keyword;
        var source = new ClassType("Tiger", "Probe", new Scope(null), null, declaration);

        var newtypeFile = new SourceText("newtype.mist", "type Jaguar = new Tiger;");
        var reference = At<TypeReferenceNode>(newtypeFile, 18, 5);
        var newtype = At<NewtypeDeclarationNode>(newtypeFile, 0, 24);
        newtype.SourceType = reference;
        var clone = new ClassType("Jaguar", "Probe", new Scope(null), null, declaration)
        {
            CloneSource = source,
            CloneSourceType = source,
            NewtypeDeclaration = newtype,
        };

        var boundary = AnalysisBoundary.Create([clone], [], [], []);

        Assert.True(boundary.Contains(declaration));
        Assert.True(boundary.Contains(keyword));
        Assert.True(boundary.Contains(newtype));
        Assert.True(boundary.Contains(reference));
        Assert.False(boundary.Contains(At<BodyTypeTypeDeclarationNode>(sourceFile, 0, 14)));
        Assert.False(boundary.Contains(At<NewtypeDeclarationNode>(newtypeFile, 0, 24)));
        Assert.False(boundary.Contains(At<TypeReferenceNode>(newtypeFile, 18, 5)));

        Assert.True(boundary.Contains(Finding(sourceFile, 0, 14)));
        Assert.True(boundary.Contains(Finding(sourceFile, 0, 5)));
        Assert.True(boundary.Contains(Finding(newtypeFile, 0, 24)));
        Assert.True(boundary.Contains(Finding(newtypeFile, 18, 5)));
        Assert.False(boundary.Contains(Finding(sourceFile, 6, 5)));
        Assert.False(boundary.Contains(Finding(newtypeFile, 5, 6)));
        Assert.False(boundary.Contains(Finding(newtypeFile, 18, 4)));
        Assert.False(boundary.Contains(Finding(new SourceText("other.mist", newtypeFile.Contents), 0, 24)));
        Assert.False(boundary.Contains(Finding(new SourceText("newtype.mist", "type Jaguar = new Lion; "), 0, 24)));
    }

    private static T At<T>(SourceText file, int offset, int length) where T : SyntaxNode, new()
    {
        return new T { Span = new Storm.Runtime.SourceSpan(offset, length), Origin = new ParsedOrigin(file) };
    }

    private static Diagnostic Finding(SourceText file, int offset, int length)
    {
        return DiagnosticFactory.Create(
            ProgramAnalysisDiagnostics.NewtypeOverSealedType,
            new SourceRange(new SourceIdentity(file), offset, length),
            PipelineStage.Analysis,
            [new TypeValue("Probe.Tiger", "Tiger")]).Occurrence;
    }
}