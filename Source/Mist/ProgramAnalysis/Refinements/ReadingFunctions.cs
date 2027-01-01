using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// The <c>local readonly</c> local functions of a body that run only while the body waits for them. A function converted to
/// a value, or called from a lambda or an async block, may run beside the body, and then a write between its guard and its
/// read would go unseen.
/// </summary>
internal static class ReadingFunctions
{
    public static HashSet<LocalFunctionStatement> Of(NestedBodies nested)
    {
        var waited = new HashSet<LocalFunctionStatement>(ReferenceEqualityComparer.Instance);
        var functions = nested.Functions;
        if(functions.Count == 0)
        {
            return waited;
        }

        var handedOn = nested.HandedOn.ToHashSet<object>(ReferenceEqualityComparer.Instance);
        waited.UnionWith(functions.Where(function => !handedOn.Contains(function.Function) && !ObjectMembers.Suspends(function.Function)));

        var closures = nested.Closures.Where(capture => capture.Inside.Count > 0).ToList();
        int before;
        do
        {
            before = waited.Count;
            foreach(var closure in closures.Where(closure => closure.Node is not LocalFunctionStatement function || !waited.Contains(function)))
            {
                _ = waited.RemoveWhere(function => closure.ExternalCalls.Contains(function.Function));
            }
        }
        while(waited.Count != before);

        _ = waited.RemoveWhere(function => function.Function.Modifiers is not { IsLocal: true, IsReadonly: true });
        return waited;
    }

    public static IEnumerable<LocalVariable> Exposed(NestedCapture capture, Func<Expression, bool> keeps)
    {
        var inside = capture.Inside;
        var assigned = capture.Stores.Select(store => (Target: (store.Target as LocalReferenceExpression)?.Local, store.Value)).ToList();
        var stores = assigned.Concat(inside.OfType<LocalDeclarationStatement>().Select(declaration => (Target: (LocalVariable?)declaration.Local, Value: declaration.Initializer)))
            .Select(store => (store.Target, Source: Handed(store.Value))).ToList();

        foreach(var captured in capture.Reads)
        {
            var names = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance) { captured };
            while(stores.Exists(store => store is { Source: { } source, Target: { } target } && names.Contains(source) && names.Add(target)))
            {
            }

            if(assigned.Exists(store => ReferenceEquals(store.Target, captured)) || names.Any(name => !ReferenceEquals(name, captured) && !capture.Own.Contains(name))
                || inside.OfType<LocalReferenceExpression>().Any(reference => names.Contains(reference.Local) && !keeps(reference)))
            {
                yield return captured;
            }
        }
    }

    private static LocalVariable? Handed(Expression? value)
    {
        return value switch
        {
            LocalReferenceExpression reference => reference.Local,
            AssignmentExpression { IsCoalescing: false } assignment => Handed(assignment.Value),
            _ => null,
        };
    }
}