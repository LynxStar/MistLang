using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

// The struct-local case also checks the resulting value at the analysis boundary.
public sealed class MemberBindingRefusalTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("unresolved-identifier", "MIST0296", 19)]
    [InlineData("unresolved-receiver-called-as-argument", "MIST0296", 19)]
    [InlineData("refused-member-access-as-an-argument", "MIST0301", 20)]
    [InlineData("refused-conditional-member-access-as-an-argument", "MIST0301", 20)]
    [InlineData("refused-static-member-as-an-argument", "MIST0301", 23)]
    [InlineData("refused-member-call-as-an-argument", "MIST0301", 20)]
    [InlineData("local-from-a-refused-member-access-passed-on", "MIST0301", 12)]
    [InlineData("local-from-an-ambiguous-call-passed-on", "MIST0386", 14)]
    [InlineData("local-from-an-ambiguous-index-passed-on", "MIST0386", 16)]
    [InlineData("unknown-receiver-member-reaches-its-call", "MIST0390", 8)]
    public void RefusalSurvivesBindingWithoutDownstreamCascades(string refusal, string diagnosticId, int column)
    {
        var f = new BindingFragments();
        var intType = f.Built.Type("Int32");
        var sink = HandBuiltModel.Class("Console");
        _ = BindingFragments.Member(sink, "WriteLine", f.Built.Type("Void"), intType);
        _ = BindingFragments.Member(sink, "WriteLine", f.Built.Type("Void"), f.Built.Type("String"));
        _ = f.Local("console", sink);
        string value;
        if(refusal.StartsWith("unresolved", StringComparison.Ordinal))
        {
            value = refusal == "unresolved-identifier" ? "missing" : "missing.Describe()";
        }
        else if(refusal == "local-from-an-ambiguous-call-passed-on")
        {
            var owner = HandBuiltModel.Class("Probe");
            _ = BindingFragments.Member(owner, "Pick", intType, f.Built.Type("UInt32"));
            _ = BindingFragments.Member(owner, "Pick", intType, f.Built.Type("Int16"));
            _ = f.Local("api", owner);
            _ = f.Local("b", f.Built.Type("Byte"));
            value = "api.Pick(b)";
        }
        else if(refusal == "local-from-an-ambiguous-index-passed-on")
        {
            var owner = HandBuiltModel.Class("Shelf");
            owner.IndexersList.Add(new Indexer(intType, [new Parameter("slot", f.Built.Type("UInt32"))], DeclarationFragments.Public) { DeclaringType = owner });
            owner.IndexersList.Add(new Indexer(intType, [new Parameter("slot", f.Built.Type("Int16"))], DeclarationFragments.Public) { DeclaringType = owner });
            _ = f.Local("shelf", owner);
            _ = f.Local("b", f.Built.Type("Byte"));
            value = "shelf[b]";
        }
        else if(refusal == "refused-static-member-as-an-argument")
        {
            f.Register(HandBuiltModel.Class("Math"));
            value = "Math.Rond()";
        }
        else
        {
            var type = refusal == "refused-conditional-member-access-as-an-argument"
                ? f.Built.Interner.GetOrCreateUnionType([f.Built.Type("String"), f.Built.Type("Void")])
                : refusal == "unknown-receiver-member-reaches-its-call" ? UnknownType.Instance : intType;
            _ = f.Local("k", type);
            value = refusal switch
            {
                "refused-conditional-member-access-as-an-argument" => "k?.Lenght",
                "refused-member-call-as-an-argument" => "k.Nope()",
                "unknown-receiver-member-reaches-its-call" => "k.Length",
                _ => "k.Lenght",
            };
        }

        if(refusal.StartsWith("local-from-", StringComparison.Ordinal))
        {
            var declaration = ParsedSyntax.Statement($"var bad = {value};");
            var bound = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(declaration, f.Binding, f.Builder));
            Assert.True(bound.Local.IsFailed);
            value = "bad";
        }

        var expression = PostfixBinder.BindPostfix(ParsedSyntax.Postfix($"console.WriteLine({value})"), f.Binding, f.Builder);
        Diagnostic diagnostic;
        if(refusal == "unknown-receiver-member-reaches-its-call")
        {
            Assert.Empty(f.Diagnostics.ToImmutableArray());
            var error = Assert.IsType<ErrorExpression>(expression);
            Assert.False(error.IsReported);
            diagnostic = Assert.IsType<Diagnostic>(error.DeferredDiagnostic);
        }
        else
        {
            diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        }

        Assert.Equal(diagnosticId, diagnostic.Number.Value);
        Assert.Equal(column, diagnostic.Position().Start.Column);
    }

    [Theory]
    [Trait("Tier", "4")]
    [InlineData("struct-local-missing-member-does-not-cascade")]
    public void StructLocalMissingMemberDoesNotCascade(string refusal)
    {
        var f = new BindingFragments();
        var point = HandBuiltModel.Struct("Point");
        point.FieldsList.Add(new Field("x", f.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = point });
        point.FieldsList.Add(new Field("y", f.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = point });
        f.Register(point);
        var declared = StatementBinder.BindStatement(ParsedSyntax.Statement("Point p;"), f.Binding, f.Builder);
        var target = PostfixBinder.BindPostfix(ParsedSyntax.Postfix("p.x"), f.Binding, f.Builder);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(20), target, HandBuiltModel.Literal(f.Built.Type("Int32"), 1L), f.Built.Type("Int32"));
        var bad = StatementBinder.BindStatement(ParsedSyntax.Statement("var bad = p.missing;"), f.Binding, f.Builder);
        var root = HandBuiltModel.Block(declared, new ExpressionStatement(assignment), bad);
        Assert.Empty(f.Built.Analyze(new DefiniteAssignmentAnalyzer(), root));
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.True(diagnostic.Number.Value == "MIST0301", refusal);
        Assert.Equal(12, diagnostic.Position().Start.Column);
    }
}