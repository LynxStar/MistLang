using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class CloneDiagnosticMemberLocationTests
{
    [Theory]
    [InlineData(7, "Stored")]
    [InlineData(17, "Balance")]
    [InlineData(27, "this[]")]
    [InlineData(37, "Refresh")]
    public void CloneOnlyFailureNamesTheMemberContainingItsLocation(int failureOffset, string expectedMember)
    {
        var sourceText = new SourceText("source.mist", "Stored...\nBalance..\nthis[]...\nRefresh..\n");
        var newtypeText = new SourceText("clone.mist", "  type Clone = new Source;");
        var source = new ClassType("Source", "Probe", new Scope(null), null, null);
        var clone = new ClassType("Clone", "Probe", new Scope(null), null, null)
        {
            CloneSource = source,
            CloneSourceType = source,
            NewtypeDeclaration = At<NewtypeDeclarationNode>(newtypeText, 2, 24),
        };
        clone.FieldsList.Add(new Field("Stored", clone, OwnershipKind.Unrestricted, default)
        {
            DeclaringType = clone,
            DeclarationNode = At<FieldDeclarationNode>(sourceText, 0, 9),
        });
        clone.PropertiesList.Add(new Property("Balance", clone, default)
        {
            DeclaringType = clone,
            DeclarationNode = At<BlockPropertyPropertyDeclarationNode>(sourceText, 10, 9),
        });
        clone.IndexersList.Add(new Indexer(clone, [new Parameter("index", source)], default)
        {
            DeclaringType = clone,
            DeclarationNode = At<IndexerDeclarationNode>(sourceText, 20, 9),
        });
        clone.MethodsList.Add(new Method("Refresh", clone, [], default)
        {
            DeclaringType = clone,
            DeclarationNode = At<MethodDeclarationNode>(sourceText, 30, 9),
        });
        var bag = new DiagnosticBag(PipelineStage.SemanticModelConstruction);
        var failure = DiagnosticFactory.Create(
            ProgramAnalysisDiagnostics.NoImplicitConversion,
            new SourceRange(new SourceIdentity(sourceText), failureOffset, 1),
            bag.Stage,
            [DiagnosticSnapshot.Type(clone), DiagnosticSnapshot.Type(source), new OptionalValue(SlotKind.Text, null)]);

        CloneDiagnostics.Run([clone], _ => bag.Admit(failure), bag);

        var finding = Assert.Single(bag.Admitted);
        Assert.Equal("MIST0418", finding.Number.Value);
        Assert.Equal(expectedMember, Assert.IsType<NameValue>(finding.Arguments[2]).Name);
        Assert.Equal(new SourceRange(new SourceIdentity(newtypeText), 2, 24), finding.Location);
        Assert.Equal(failure.Occurrence.Ordinal, finding.Cause);
    }

    [Fact]
    public void AFailureInTheClonesOwnWithBlockKeepsItsRuleAndItsPlace()
    {
        var text = new SourceText("clone.mist", "type Clone = new Source; with Clone : ICount { }");
        var source = new ClassType("Source", "Probe", new Scope(null), null, null);
        var clone = new ClassType("Clone", "Probe", new Scope(null), null, null)
        {
            CloneSource = source,
            CloneSourceType = source,
            NewtypeDeclaration = At<NewtypeDeclarationNode>(text, 0, 24),
        };
        var contract = new AbstractType("ICount", "Probe", new Scope(null), null, null);
        clone.ConformancesList.Add(new ConformanceDeclaration(clone, contract, "Probe", [], [], At<NewtypeDeclarationNode>(text, 25, 23)));
        var bag = new DiagnosticBag(PipelineStage.SemanticModelConstruction);
        var failure = DiagnosticFactory.Create(
            ProgramAnalysisDiagnostics.ConformanceSlotUnanswered,
            new SourceRange(new SourceIdentity(text), 25, 23),
            bag.Stage,
            [DiagnosticSnapshot.Type(clone), DiagnosticSnapshot.Type(contract), new NameValue("int Missing()")]);

        CloneDiagnostics.Run([clone], _ => bag.Admit(failure), bag);

        var finding = Assert.Single(bag.Admitted);
        Assert.Equal("MIST0189", finding.Number.Value);
        Assert.Equal(new SourceRange(new SourceIdentity(text), 25, 23), finding.Location);
    }

    private static T At<T>(SourceText text, int offset, int length) where T : Storm.Runtime.SyntaxNode, new()
    {
        return new T { Origin = new ParsedOrigin(text), Span = new Storm.Runtime.SourceSpan(offset, length) };
    }
}