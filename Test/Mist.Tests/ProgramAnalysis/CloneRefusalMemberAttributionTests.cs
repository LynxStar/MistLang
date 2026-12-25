using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class CloneRefusalMemberAttributionTests
{
    private readonly ClassType tiger = new("Tiger", "Probe", new Scope(null), null, null);
    private readonly MemberModifiers publicMember = new() { Accessibility = Accessibility.Public };

    [Fact]
    public void BarePropertyNamesTheBlockingProperty()
    {
        var source = new SourceText("clone.mist", "Mate");
        var property = new Property("Mate", tiger, publicMember) { DeclaringType = tiger };
        var access = new PropertyReferenceExpression(Node(source, 0, 4), property);

        Assert.Equal("Mate", CloneConversionRefusals.MemberAt([access], Failure(source, 0, 4)));
    }

    [Fact]
    public void ExtensionPropertyNamesThePropertyRatherThanItsCarrier()
    {
        var source = new SourceText("clone.mist", "this.SharedMate");
        var receiver = new ThisExpression(Node(source, 0, 4), tiger);
        var property = new Property("SharedMate", tiger, publicMember);
        var access = new ExtensionPropertyAccessExpression(Node(source, 4, 11), receiver, property, "TigerExtensions", tiger);

        Assert.Equal("SharedMate", CloneConversionRefusals.MemberAt([access, receiver], Failure(source, 4, 11)));
    }

    [Fact]
    public void QualifiedAccessNamesTheMemberRatherThanItsReceiver()
    {
        var source = new SourceText("clone.mist", "this.Partner");
        var receiver = new ThisExpression(Node(source, 0, 4), tiger);
        var property = new Property("Partner", tiger, publicMember) { DeclaringType = tiger };
        var access = new MemberAccessExpression(Node(source, 4, 8), receiver, "Partner", tiger,
            member: new PropertyResult(property, tiger, []));

        Assert.Equal("Partner", CloneConversionRefusals.MemberAt([access, receiver], Failure(source, 4, 8)));
    }

    [Fact]
    public void SelectedInvocationNamesTheCalledMethod()
    {
        var source = new SourceText("clone.mist", "CopyMate()");
        var method = new Method("CopyMate", tiger, [], publicMember) { DeclaringType = tiger };
        var node = Node(source, 8, 2);
        var callee = new MethodReferenceExpression(node, method);
        var invocation = new InvocationExpression(node, callee, [], tiger, method, []);

        Assert.Equal("CopyMate", CloneConversionRefusals.MemberAt([invocation], Failure(source, 8, 2)));
    }

    private static SyntaxNode Node(SourceText source, int offset, int length)
    {
        return new TrueLiteralExpressionPrimaryNode
        {
            Span = new Storm.Runtime.SourceSpan(offset, length),
            Origin = new ParsedOrigin(source),
        };
    }

    private static Diagnostic Failure(SourceText source, int offset, int length)
    {
        return DiagnosticFixtures.Occurrence(ProgramAnalysisDiagnostics.ConstraintNotSatisfied.Number.Value,
            DiagnosticSeverity.Error, PipelineStage.Analysis, "blocked", new SourceRange(new SourceIdentity(source), offset, length));
    }
}