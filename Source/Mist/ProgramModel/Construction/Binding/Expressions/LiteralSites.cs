using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class NumericLiteralSite(BuilderContext context, WellKnownType wellKnown) : INumericLiteralSite
{
    public IFailureValue OutOfRange(SyntaxNode node, string lexeme)
    {
        context.Diagnostics.ReportAtNodeTyped(
            ProgramModelDiagnostics.NumericLiteralOutOfRange, node, null, new TextValue(lexeme),
            new TypeValue(wellKnown.FullyQualifiedName, wellKnown.Keyword ?? wellKnown.Name));
        return new ErrorExpression(node);
    }

    public IFailureValue Constant(SyntaxNode node, object value)
    {
        return new LiteralExpression(node, value, context.Resolver.LookupWellKnown(wellKnown));
    }
}

internal sealed class TextLiteralSite(BuilderContext context) : ITextLiteralSite
{
    public IFailureValue String(SyntaxNode node, string body)
    {
        return new LiteralExpression(node, body, context.Resolver.LookupWellKnown(WellKnownTypes.String));
    }

    public IFailureValue Regex(SyntaxNode node, string body, IMistType? target)
    {
        return new RegexLiteralExpression(node, body, target ?? context.Resolver.LookupWellKnown(WellKnownTypes.Regex));
    }
}