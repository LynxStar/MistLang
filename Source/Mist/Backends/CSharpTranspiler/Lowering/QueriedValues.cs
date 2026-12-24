using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The hidden values a query over an <c>IQueryable</c> passes. Mist binds the query to <c>Enumerable</c>, but C# prefers
/// <c>Queryable</c> and turns each lambda into an expression tree, which admits no attribute, statement body, collection
/// expression, pattern or switch, and witnesses and factories are written with all of them. Each is therefore named by a
/// switch around the whole query, where it is ordinary code, and the lambda reads the name. A captured value may be the
/// lambda's own, so what reads one is named as a delegate and the lambda calls it with the value. What still mentions a
/// parameter of the query's lambdas stays where it is written.
/// </summary>
internal sealed partial class QueriedValues : IDisposable
{
    private const string Queryable = "System.Linq.IQueryable";

    [ThreadStatic]
    private static QueriedValues? current;

    private readonly List<(string Value, string Name)> named = [];

    private readonly HashSet<string> own;

    private List<(SlotCapture Capture, string Type, string Value)>? captured;

    private QueriedValues(Expression query)
    {
        own = [.. BodyWalker.DescendantsAndSelf(query).OfType<LambdaExpression>().SelectMany(lambda => lambda.Parameters).Select(LocalNames.Identifier)];
        current = this;
    }

    public static QueriedValues? Enter(Expression expression)
    {
        return current is null && ClosingWitnesses.HoldsLengths && IsQuery(expression) ? new QueriedValues(expression) : null;
    }

    public static string? Named(Func<string> type, Func<string?> write)
    {
        if(current is not { captured: null } query)
        {
            return write();
        }

        query.captured = [];
        try
        {
            return write() is { } value ? query.Read(value, type) : null;
        }
        finally
        {
            query.captured = null;
        }
    }

    public static string Captured(SlotCapture capture, string type, string value)
    {
        if(current?.captured is not { } captured)
        {
            return value;
        }

        var index = captured.FindIndex(each => ReferenceEquals(each.Capture, capture) && each.Value == value);
        if(index < 0)
        {
            index = captured.Count;
            captured.Add((capture, type, value));
        }

        return Parameter(index);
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

    private string Read(string value, Func<string> type)
    {
        if(!value.AsSpan().ContainsAny('[', '{') || Identifiers().Matches(value).Any(word => own.Contains(word.Value)))
        {
            return captured!.Index().Aggregate(value, (text, each) => text.Replace(Parameter(each.Index), each.Item.Value, StringComparison.Ordinal));
        }

        if(captured!.Count == 0)
        {
            return Name($"({type()})({value})");
        }

        var taken = string.Join(", ", captured.Select((each, i) => $"{each.Type} {Parameter(i)}"));
        var function = $"{TypeNames.Of("System.Func")}<{string.Join(", ", captured.Select(each => each.Type).Append(type()))}>";
        return $"{Name($"({function})(({taken}) => {value})")}({string.Join(", ", captured.Select(each => each.Value))})";
    }

    private static string Parameter(int index)
    {
        return $"__c{index}ǀqueried";
    }

    [GeneratedRegex(@"@?\w+")]
    private static partial Regex Identifiers();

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