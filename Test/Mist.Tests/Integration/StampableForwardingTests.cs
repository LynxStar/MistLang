using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.BindingFragments;

namespace Mist.Tests.Integration;

[Trait("Tier", "4")]
public sealed class StampableForwardingTests
{
    [Fact]
    public void BindingToAnalysis_ConstraintsDeclaredAfterBothUsesReachTheirOwnSites()
    {
        var f = new BindingFragments();
        var forward = new ClassType("Forward<>", "Probe", f.Types, null, null);
        forward.TypeParametersList.Add(new TypeParameter("T", 0, forward.Scope, forward));
        var gate = new ClassType("Gate<>", "Probe", f.Types, null, null);
        var typeSlot = new TypeParameter("T", 0, gate.Scope, gate);
        gate.TypeParametersList.Add(typeSlot);
        f.Register(gate);

        var reference = ParsedSyntax.Parse("              Gate<T>", MistParser.WithPositions.ParseSingleTypeRef);
        _ = f.Builder.Resolver.Resolve(reference, forward.Scope);

        var use = new ClassType("Use", "Probe", f.Types, null, null);
        var caller = new MethodScope(use.Scope) { IsStatic = true };
        caller.DeclareType("T", new TypeParameter("T", 0, caller, null));
        f.Binding.Scope = new BodyScope(caller);
        var need = new Method("Need", f.Built.Type("Void"), [], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = use,
            Scope = new MethodScope(use.Scope) { IsStatic = true },
        };
        use.MethodsList.Add(need);
        var methodSlot = Parameter(need, "T");
        methodSlot.DeclaringMethod = need;
        var call = ParsedSyntax.Postfix("                                             Need<T>()");
        Assert.Same(need, Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(call, f.Binding, f.Builder)).Method);

        var constraints = new ConstraintResolver(f.Builder, f.Builder.Resolver);
        constraints.ResolveGeneric([Clause(60)], [typeSlot], gate.Scope);
        constraints.ResolveGeneric([Clause(75)], [methodSlot], need.Scope);
        Assert.Empty(f.Diagnostics.Admitted);

        var analyzer = new ConstraintAnalyzer();
        var diagnostics = new DiagnosticBag();
        var sourcePath = DiagnosticHelper.ResolveLocation(reference).Location.Path!;
        analyzer.Analyze(new AnalysisContext(f.Built.Model, new AnalysisScope([], [], [], []), [], new Dictionary<object, SourceRoot>(),
            new Dictionary<object, Expression>(), new HashSet<string>(StringComparer.Ordinal) { sourcePath }, diagnostics,
            analyzer.Id, CloneConversionRefusals.None, new()));
        var errors = diagnostics.ToImmutableArray();

        Assert.Equal([15, 46], errors.Select(error => error.Position().Start.Column).Order());
        Assert.All(errors, error =>
        {
            Assert.Equal("MIST0178", error.Number.Value);
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
            Assert.Contains("stampable", error.Message, StringComparison.Ordinal);
        });
    }

    private static GenericConstraintClauseWhereClauseNode Clause(int offset)
    {
        return (GenericConstraintClauseWhereClauseNode)ParsedSyntax.Parse(
            new string(' ', offset) + "where T: stampable", MistParser.WithPositions.ParseWhereClause);
    }
}