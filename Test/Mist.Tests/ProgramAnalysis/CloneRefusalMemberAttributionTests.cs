using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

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
        var name = ParsedSyntax.Parse(source.Contents, MistParser.WithPositions.ParsePrimary, source.Path);
        var access = new PropertyReferenceExpression(name, property);

        Assert.Equal("Mate", CloneConversionRefusals.MemberAt([access], Failure(source, 0, 4)));
    }

    [Fact]
    public void ExtensionPropertyNamesThePropertyRatherThanItsCarrier()
    {
        var source = new SourceText("clone.mist", "this.SharedMate");
        var syntax = ParsedSyntax.Parse(source.Contents, MistParser.WithPositions.ParsePostfix, source.Path);
        var receiver = new ThisExpression(syntax.Target, tiger);
        var property = new Property("SharedMate", tiger, publicMember);
        var access = new ExtensionPropertyAccessExpression(syntax.Suffix.Single(), receiver, property, "TigerExtensions", tiger);

        Assert.Equal("SharedMate", CloneConversionRefusals.MemberAt([access, receiver], Failure(source, 4, 11)));
    }

    [Fact]
    public void QualifiedAccessNamesTheMemberRatherThanItsReceiver()
    {
        var source = new SourceText("clone.mist", "this.Partner");
        var syntax = ParsedSyntax.Parse(source.Contents, MistParser.WithPositions.ParsePostfix, source.Path);
        var receiver = new ThisExpression(syntax.Target, tiger);
        var property = new Property("Partner", tiger, publicMember) { DeclaringType = tiger };
        var access = new MemberAccessExpression(syntax.Suffix.Single(), receiver, "Partner", tiger,
            member: new PropertyResult(property, tiger, []));

        Assert.Equal("Partner", CloneConversionRefusals.MemberAt([access, receiver], Failure(source, 4, 8)));
    }

    [Fact]
    public void SelectedInvocationNamesTheCalledMethod()
    {
        var source = new SourceText("clone.mist", "CopyMate()");
        var method = new Method("CopyMate", tiger, [], publicMember) { DeclaringType = tiger };
        var syntax = ParsedSyntax.Parse(source.Contents, MistParser.WithPositions.ParsePostfix, source.Path);
        var node = syntax.Suffix.Single();
        var callee = new MethodReferenceExpression(node, method);
        var invocation = new InvocationExpression(node, callee, [], tiger, method, []);

        Assert.Equal("CopyMate", CloneConversionRefusals.MemberAt([invocation], Failure(source, 8, 2)));
    }

    private static Diagnostic Failure(SourceText source, int offset, int length)
    {
        return DiagnosticFixtures.Occurrence(ProgramAnalysisDiagnostics.ConstraintNotSatisfied.Number.Value,
            DiagnosticSeverity.Error, PipelineStage.Analysis, "blocked", new SourceRange(new SourceIdentity(source), offset, length));
    }
}