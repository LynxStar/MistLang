using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class UnsafeReach
{
    /// <summary>
    /// A setter accessor returns nothing, so an assignment read as a value answers with what it stored, at the
    /// type of the storage and without calling the getter, as C# answers one written directly.
    /// </summary>
    private string Assigned(bool inPlace, string target, string key, string set, string value)
    {
        var (passed, _, setter) = Accessors(inPlace);
        var helper = accessors.Helper(inPlace ? "AssignedInPlace" : "Assigned", name =>
        [
            $"private static __T {name}<__TTarget, __TKey, __T>({passed}__TTarget target, __TKey key, __T value, {setter}<__TTarget, __TKey, __T> set)",
            "{",
            "    set(target, key, value);",
            "    return value;",
            "}",
        ]);

        return $"{helper}({target}, {key}, {value}, ({passed}__t, __k, __v) => {set})";
    }

    private static string Stored(AssignmentExpression assignment, Func<Expression, string> render)
    {
        return $"({TypeNameEmitter.Emit(assignment.Target.Type)})({render(assignment.Value)})";
    }
}