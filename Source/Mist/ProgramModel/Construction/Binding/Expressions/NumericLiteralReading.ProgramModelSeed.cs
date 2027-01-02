using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface INumericLiteralSite
{
    IFailureValue OutOfRange(SyntaxNode node, string lexeme);
    IFailureValue Constant(SyntaxNode node, object value);
}

internal static class NumericLiteralReading
{
    public static IFailureValue Bind(SyntaxNode node, string lexeme, object? value, INumericLiteralSite site)
    {
        if(value is null)
        {
            return site.OutOfRange(node, lexeme);
        }

        return site.Constant(node, value);
    }
}