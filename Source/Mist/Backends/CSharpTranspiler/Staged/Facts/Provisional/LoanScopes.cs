using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

internal static class LoanScopes
{
    public static (IEnumerable<Expression> Scope, IEnumerable<Expression> Expression) Of(
        TemporaryOwners owners, Expression root, bool repeated, bool initializer)
    {
        var fresh = owners.Fresh(root);
        var scope = repeated ? [] : fresh;
        if(initializer)
        {
            scope = scope.Concat(owners.Initializing(root).Except(owners.InitializerReceivers(root)));
        }

        return (scope, owners.Lent(root).Concat(repeated ? fresh : []));
    }
}