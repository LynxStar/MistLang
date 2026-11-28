using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What a <c>ref</c> local or a <c>ref</c> argument lends (ownership-v3 Requirement 9.4): each location
/// <see cref="RefAliases"/> resolves it to, at the nearest <see cref="Place"/> that holds state. The loan is interior when the
/// location runs below that place, as <c>ref this.T.Id</c> runs below <c>this.T</c>: the alias then survives a write of the
/// location itself, but not a write that replaces the object holding it. A <c>ref</c>-returning call with no body here lends
/// every owned operand it is given, interior, since nothing says which location inside them it returns.
/// </summary>
internal static class RefLoans
{
    public static IReadOnlyList<(Place Place, bool Interior)> Of(Expression location, LocalVariable? self, Func<LocalVariable, Expression?> referent)
    {
        var loans = new List<(Place Place, bool Interior)>();

        foreach(var alias in RefAliases.Of(location, referent))
        {
            if(Lent(alias, self, referent) is { } loan && !loans.Contains(loan))
            {
                loans.Add(loan);
            }
        }

        if(loans.Count == 0 && OwnershipAnalyzer.Unwrapped(location) is InvocationExpression { Signature: { Modifiers.IsRef: true } signature } call
            && (signature.SourceDeclaration ?? signature).Body is null && !DeclarationTiers.RefusesRefReturn(signature))
        {
            var operands = call.Arguments.Prepend(ThisTiers.ReceiverOf(call)).OfType<Expression>().Where(operand => OwnedSlots.IsOwnedValue(operand.Type));

            foreach(var operand in operands)
            {
                if(Place.Nearest(OwnershipAnalyzer.Unwrapped(operand), self, referent) is { } place && !loans.Contains((place, true)))
                {
                    loans.Add((place, true));
                }
            }
        }

        return loans;
    }

    private static (Place Place, bool Interior)? Lent(RefAliases.Aliased alias, LocalVariable? self, Func<LocalVariable, Expression?> referent)
    {
        Place? holder;
        var interior = false;

        if(alias.UnderThis)
        {
            holder = self is null ? null : Place.Of(self);
        }
        else
        {
            holder = Place.Of(alias.Root!, self, referent);

            if(holder is null)
            {
                holder = Place.Nearest(OwnershipAnalyzer.Unwrapped(alias.Root!), self, referent);
                interior = true;
            }
        }

        if(holder is null)
        {
            return null;
        }

        foreach(var field in alias.Path)
        {
            if(!interior && Place.Holds(field, holder.Type))
            {
                holder = holder.Child(field);
            }
            else
            {
                interior = true;
            }
        }

        return (holder, interior);
    }
}