using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// One body and the value it is asked about: <c>this</c> when <see cref="Value"/> is null, a parameter or local that
/// holds it, an expression that names it, or, for <see cref="Constrained"/>, every value of a type parameter declared
/// <c>readonly</c>. <see cref="IsPlace"/> says that it is storage inside a value, not a reference to one. A body that
/// may not be the one that runs, an abstract slot's or a .NET member's, is never seen.
/// </summary>
internal readonly record struct ValueBody(object Root, object? Value, bool IsPlace)
{
    public static readonly object Constrained = new();

    public static ValueBody? Entered(object? member, bool setter = false)
    {
        return member switch
        {
            Method method => Seen(method.DeclaringType, method.SourceDeclaration?.Body ?? method.Body, (method.SourceDeclaration ?? method).DeclaringBlock?.Receiver),
            Property property => Seen(property.DeclaringType, BodyOf(setter ? property.Setter : property.Getter), property.DeclaringBlock?.Receiver),
            Indexer indexer => Seen(indexer.DeclaringType, BodyOf(setter ? indexer.Setter : indexer.Getter), null),
            _ => null,
        };
    }

    public static ValueBody? Lent(Method? callee, int slot, bool isPlace)
    {
        var declaration = callee?.SourceDeclaration ?? callee;
        return declaration is null || slot >= declaration.ParametersList.Count
            ? null
            : Seen(declaration.DeclaringType, declaration.Body, declaration.ParametersList[slot], isPlace);
    }

    public static bool IsMember(Method method)
    {
        return method.DeclaringType is not null || method.DeclaringBlock is not null;
    }

    private static object? BodyOf(PropertyAccessor? accessor)
    {
        return (object?)accessor?.Body ?? accessor?.ExpressionBody;
    }

    private static ValueBody? Seen(MemberType? declaring, object? body, object? value, bool isPlace = false)
    {
        return body is null || declaring is AbstractType ? null : new ValueBody(body, value, isPlace);
    }
}