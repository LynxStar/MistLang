using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// An array literal bound before its parameter was known, read against that parameter afterwards: each element
/// against the parameter's element type, as the same literal is where one overload alone could take it.
/// </summary>
internal static class ArrayLiteralConversion
{
    public static bool Fits(ArrayLiteralExpression literal, IMistType target, TypeInterner interner)
    {
        return ArrayLiteralTargeting.Fits(literal, target, new ArrayLiteralFacts(interner));
    }

    public static bool IsNeeded(ArrayLiteralExpression literal, IMistType target, TypeInterner interner)
    {
        return ArrayLiteralTargeting.IsNeeded(literal, target, new ArrayLiteralFacts(interner));
    }
}