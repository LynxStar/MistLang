using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The hidden values a query over an <c>IQueryable</c> passes. Mist binds the query to <c>Enumerable</c>, but C# prefers
/// <c>Queryable</c> and turns each lambda into an expression tree, which admits no attribute, statement body, collection
/// expression, pattern or switch, and witnesses and factories are written with all of them. Each is therefore named by a
/// switch around the whole query, where it is ordinary code, and the lambda reads the name. One that reads a captured
/// value stays where it is written, since the value may be the lambda's own.
/// </summary>
internal sealed class QueriedValues : IDisposable
{
    private const string Queryable = "System.Linq.IQueryable";

    [ThreadStatic]
    private static QueriedValues? current;

    private readonly List<(string Value, string Name)> named = [];

    private bool building;

    private QueriedValues()
    {
        current = this;
    }

    public static QueriedValues? Enter(Expression expression)
    {
        return current is null && ClosingWitnesses.HoldsLengths && IsQuery(expression) ? new QueriedValues() : null;
    }

    public static string? Named(IMistType type, string? delegateType, Func<string?> write)
    {
        if(current is not { building: false } query)
        {
            return write();
        }

        query.building = true;
        try
        {
            var value = write();
            return value is null || !value.AsSpan().ContainsAny('[', '{') || SlotReach.Captured(type).Any() ? value
                : query.Name(delegateType is null ? value : $"({delegateType})({value})");
        }
        finally
        {
            query.building = false;
        }
    }

    public string Around(string query)
    {
        return named.AsEnumerable().Reverse().Where(value => query.Contains(value.Name, StringComparison.Ordinal))
            .Aggregate(query, (inner, value) => $"({value.Value} switch {{ var {value.Name} => {inner} }})");
    }

    public void Dispose()
    {
        current = null;
    }

    private string Name(string value)
    {
        var index = named.FindIndex(each => each.Value == value);
        if(index < 0)
        {
            index = named.Count;
            named.Add((value, $"{BodyEmitter.TemporaryName()}ǀqueried"));
        }

        return named[index].Name;
    }

    private static bool IsQuery(Expression expression)
    {
        return expression is InvocationExpression { Receiver: MemberAccessExpression { Receiver: var source }, Method.DeclaringBlock.DeclarationNode: null } call
            && !OptionalUnion.IsVoid(call.Type) && call.Arguments.Any(argument => argument is LambdaExpression)
            && BodyWalker.DescendantsAndSelf(source).OfType<Expression>().Any(node => IsQueryable(node.Type))
            && !BodyWalker.DescendantsAndSelf(call).Any(node => node is LambdaExpression { Body: not null });
    }

    private static bool IsQueryable(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is AbstractType definition
            ? AbstractInheritance.Reached([definition], interner: null).Any(reached => reached.Definition.FullyQualifiedName == Queryable)
            : ClrCallbacks.Implements(type, Queryable);
    }
}