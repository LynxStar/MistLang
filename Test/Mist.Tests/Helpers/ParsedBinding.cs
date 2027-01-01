using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Tests.Helpers;

internal static class ParsedBinding
{
    public static Expression Bind(this BindingFragments fragments, string text)
    {
        return PostfixBinder.BindPostfix(ParsedSyntax.Postfix(text), fragments.Binding, fragments.Builder);
    }

    public static Pattern? BindPattern(this BindingFragments fragments, string text, IMistType input)
    {
        var syntax = ParsedSyntax.Parse(text, MistParser.WithPositions.ParsePattern);
        return PatternBinder.Bind(syntax, input, InBody(fragments), fragments.Builder);
    }

    public static Expression BindRelational(this BindingFragments fragments, string text)
    {
        var syntax = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseRelational);
        return OperatorBinder.BindRelational(syntax, InBody(fragments), fragments.Builder, out _);
    }

    public static Expression BindPostfix(this BindingFragments fragments, string text)
    {
        return PostfixBinder.BindPostfix(ParsedSyntax.Postfix(text), InBody(fragments), fragments.Builder);
    }

    public static Expression BindPostfix(this BindingFragments fragments, string text, BindingContext binding)
    {
        return PostfixBinder.BindPostfix(ParsedSyntax.Postfix(text), binding, fragments.Builder);
    }

    public static Statement BindStatement(this BindingFragments fragments, string text)
    {
        return StatementBinder.BindStatement(ParsedSyntax.Statement(text), InBody(fragments), fragments.Builder);
    }

    public static Block BindStatements(this BindingFragments fragments, string text, Scope? parent = null)
    {
        var block = ParsedSyntax.Parse($"{{ {text} }}", MistParser.WithPositions.ParseBlock);
        return BodyBinder.BindStatementList(block, block.Statements, new BodyScope(parent ?? fragments.Scope),
            fragments.Binding, fragments.Builder);
    }

    public static IEnumerable<Diagnostic> Errors(this BindingFragments fragments, string? id = null)
    {
        return fragments.Diagnostics.ToImmutableArray()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && (id is null || diagnostic.Number.Value == id));
    }

    private static BindingContext InBody(BindingFragments fragments)
    {
        return new BindingContext(new BodyScope(fragments.Scope), fragments.Binding.ReturnType, fragments.Binding);
    }
}