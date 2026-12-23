using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// An array literal bound before its parameter was known, read against that parameter afterwards: each element
/// against the parameter's element type, as the same literal is where one overload alone could take it.
/// </summary>
internal static class ArrayLiteralConversion
{
    public static bool Fits(ArrayLiteralExpression literal, IMistType target, TypeInterner interner)
    {
        return LiteralBinder.ArrayElementType(target) is { } slot and not ErrorType
            && ConversionClassifier.IsImplicit(Closing(literal, slot, interner), target, interner)
            && literal.Elements.All(element => fitsElement(element, BorrowedElements.EntryTarget(slot, element)));

        bool fitsElement(Expression element, IMistType entry)
        {
            return element is ArrayLiteralExpression nested
                ? (!nested.HasNoCommonType && ConversionClassifier.IsImplicit(nested.Type, entry, interner)) || Fits(nested, entry, interner)
                : TupleLiteralConversion.FitsElement(element, entry, interner);
        }
    }

    public static bool IsNeeded(ArrayLiteralExpression literal, IMistType target, TypeInterner interner)
    {
        return literal.HasNoCommonType
            || !ConversionClassifier.IsImplicit(literal.Type, target, interner)
            || (LiteralBinder.ArrayElementType(target) is { } slot
                && LiteralBinder.ArrayElementType(slot) is not null
                && !ConversionRelation.IsIdentity(literal.ElementType, slot)
                && literal.Elements.All(element => element is ArrayLiteralExpression));
    }

    public static ArrayLiteralExpression At(
        ArrayLiteralExpression literal, IMistType target, TypeInterner interner, (Scope Scope, BuilderContext Context) site)
    {
        var slot = LiteralBinder.ArrayElementType(target)!;
        var elements = literal.Elements.Select(element =>
        {
            var entry = BorrowedElements.EntryTarget(slot, element);

            return element is ArrayLiteralExpression nested && LiteralBinder.ArrayElementType(entry) is not null
                ? At(nested, entry, interner, site)
                : ImplicitConversions.At(element, entry, interner, site);
        });

        return new ArrayLiteralExpression(literal.Node, slot, [.. elements], Closing(literal, slot, interner)) { IsTargetTyped = true };
    }

    private static ConstructedType Closing(ArrayLiteralExpression literal, IMistType element, TypeInterner interner)
    {
        var array = (ConstructedType)literal.Type;

        return interner.GetOrCreateConstructedType(array.Definition, [element, .. array.TypeArguments.Skip(1)]);
    }
}