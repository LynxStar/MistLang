using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// The <c>local readonly</c> local functions of a body that run only while the body waits for them. A function converted to
/// a value, or called from a lambda or an async block, may run beside the body, and then a write between its guard and its
/// read would go unseen.
/// </summary>
internal static class ReadingFunctions
{
    public static HashSet<LocalFunctionStatement> Of(IReadOnlyList<object> nodes)
    {
        var waited = new HashSet<LocalFunctionStatement>(ReferenceEqualityComparer.Instance);
        var functions = nodes.OfType<LocalFunctionStatement>().ToList();
        if(functions.Count == 0)
        {
            return waited;
        }

        var handedOn = HandedOn(nodes);
        waited.UnionWith(functions.Where(function => !handedOn.Contains(function.Function) && !ObjectMembers.Suspends(function.Function)));

        var closures = nodes.Where(node => Captures.Of(node).Inside.Count > 0).ToList();
        int before;
        do
        {
            before = waited.Count;
            foreach(var closure in closures.Where(closure => closure is not LocalFunctionStatement function || !waited.Contains(function)))
            {
                var inside = Captures.Of(closure).Inside;
                var called = inside.Select(LocalFunctionReads.Entered).OfType<Method>().Select(Declaration).ToHashSet<object>(ReferenceEqualityComparer.Instance);
                called.ExceptWith(inside.OfType<LocalFunctionStatement>().Select(function => function.Function));
                _ = waited.RemoveWhere(function => called.Contains(function.Function));
            }
        }
        while(waited.Count != before);

        _ = waited.RemoveWhere(function => function.Function.Modifiers is not { IsLocal: true, IsReadonly: true });
        return waited;
    }

    public static IEnumerable<LocalVariable> Exposed(LocalFunctionStatement function, Func<Expression, bool> keeps, CompoundAssignments compounds)
    {
        var inside = Captures.Inside(function);
        var own = Captures.OwnNames(function.Parameters, inside);
        var assigned = inside.SelectMany(node => WriteEffects.Captured(node, compounds)).Select(store => (Target: (store.Target as LocalReferenceExpression)?.Local, store.Value)).ToList();
        var stores = assigned.Concat(inside.OfType<LocalDeclarationStatement>().Select(declaration => (Target: (LocalVariable?)declaration.Local, Value: declaration.Initializer)))
            .Select(store => (store.Target, Source: Handed(store.Value))).ToList();

        foreach(var captured in Captures.Outer(function))
        {
            var names = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance) { captured };
            while(stores.Exists(store => store is { Source: { } source, Target: { } target } && names.Contains(source) && names.Add(target)))
            {
            }

            if(assigned.Exists(store => ReferenceEquals(store.Target, captured)) || names.Any(name => !ReferenceEquals(name, captured) && !own.Contains(name))
                || inside.OfType<LocalReferenceExpression>().Any(reference => names.Contains(reference.Local) && !keeps(reference)))
            {
                yield return captured;
            }
        }
    }

    private static HashSet<object> HandedOn(IReadOnlyList<object> nodes)
    {
        var callees = nodes.OfType<InvocationExpression>().Select(call => call.Receiver).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        return nodes.Select(node => node switch
        {
            FunctionReferenceExpression reference => reference.Method,
            MethodReferenceExpression reference when !callees.Contains(reference) => reference.Method,
            _ => null,
        }).OfType<Method>().Select(Declaration).ToHashSet<object>(ReferenceEqualityComparer.Instance);
    }

    private static Method Declaration(Method method)
    {
        return method.SourceDeclaration ?? method;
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