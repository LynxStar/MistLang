using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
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
/// switch around the whole query, where it is ordinary code, and the lambda reads the name. A captured value may be the
/// lambda's own, so what reads one is named as a delegate and the lambda calls it with the value, and so is a type test
/// that compares more than the C# type. A lambda C# writes with statements is never a tree, and what it passes may read
/// its locals, so its values stay where they are written. A name a pattern binds and a member of an anonymous type have
/// the type C# infers, so either may be a query where Mist sees only a sequence.
/// </summary>
internal sealed class QueriedValues : IDisposable
{
    private const string Queryable = "System.Linq.IQueryable";

    [ThreadStatic]
    private static QueriedValues? current;

    private readonly List<(string Value, string Name)> named = [];

    private readonly QueriedValues? enclosing = current;

    private List<(object Source, string Type, string Value)>? captured;

    private QueriedValues()
    {
    }

    public static bool Names => current is { captured: null };

    public static bool Wraps(Expression expression)
    {
        return current is null && ClosingWitnesses.HoldsLengths && IsQuery(expression);
    }

    public static QueriedValues? Enter(Expression expression)
    {
        return Wraps(expression) ? current = new QueriedValues() : null;
    }

    public static IDisposable? EnterStatements()
    {
        if(current is not { captured: null })
        {
            return null;
        }

        var statements = new QueriedValues();
        current = null;
        return statements;
    }

    public static string? Named(Func<string> type, Func<string?> write)
    {
        return Named(type, write, value => value.AsSpan().ContainsAny('[', '{'));
    }

    public static string Tested(Func<string> type, Func<string> write)
    {
        return Named(type, write, test => test.Contains(" && ", StringComparison.Ordinal))!;
    }

    private static string? Named(Func<string> type, Func<string?> write, Func<string, bool> refused)
    {
        if(current is not { captured: null } query)
        {
            return write();
        }

        query.captured = [];
        try
        {
            return write() is { } value ? query.Read(value, type, refused(value)) : null;
        }
        finally
        {
            query.captured = null;
        }
    }

    public static string Captured(object source, string type, string value)
    {
        if(current?.captured is not { } captured)
        {
            return value;
        }

        var index = captured.FindIndex(each => ReferenceEquals(each.Source, source) && each.Value == value);
        if(index < 0)
        {
            index = captured.Count;
            captured.Add((source, type, value));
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
        current = enclosing;
    }

    private string Read(string value, Func<string> type, bool names)
    {
        if(!names)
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
            && BodyWalker.DescendantsAndSelf(source).OfType<Expression>().Any(node => IsQueryable(node.Type) || (IsInferred(node) && Present(source.Type) is AbstractType));
    }

    private static bool IsInferred(Expression node)
    {
        return node is LocalReferenceExpression { Local.IsPatternBound: true } || Present(node.Type) is AnonymousType;
    }

    private static IMistType Present(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is UnionType union && OptionalUnion.InnerType(union) is { } present ? Present(present) : PurityJudge.DefinitionOf(type);
    }

    private static bool IsQueryable(IMistType type)
    {
        var present = Present(type);
        return present is AbstractType definition
            ? AbstractInheritance.Reached([definition], interner: null).Any(reached => reached.Definition.FullyQualifiedName == Queryable)
            : ClrCallbacks.Implements(present, Queryable);
    }
}