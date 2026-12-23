using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The reads that hand their reader a value nothing else can hold: an operator, a slice and a getter that makes every
/// value it returns, looking through the Mist members it calls. An unknown answer counts as held, because ending a held
/// value takes it from its holder and awaiting a held task can wait forever; an abstract member and a CLR one are unknown.
/// A relevant local has ended by the time the member that declares it returns it, so that one is not handed over either.
/// </summary>
internal sealed class YieldedReads
{
    private readonly Dictionary<(object Member, bool Result), bool> answers = [];

    private YieldedReads()
    {
    }

    public static bool Yields(Expression read)
    {
        return new YieldedReads().OfRead(read, result: false) == true;
    }

    public static bool SharesResult(Expression read)
    {
        return TaskResult.Awaits(read.Type) && new YieldedReads().OfRead(read, result: true) == false;
    }

    private bool? OfRead(Expression read, bool result)
    {
        return read switch
        {
            ArrayLiteralExpression array => !result && Elements(array),
            BinaryExpression { Operator: { } called } => Makes(called, result),
            UnaryExpression { Operator: { } called } => Makes(called, result),
            IndexExpression { Slice.Method: { } sliced } => Makes(sliced, result),
            IndexExpression index when(index.Slice?.Indexer ?? index.Indexer ?? index.FromEnd?.Indexer) is { } indexer
                => Makes(indexer.Getter, indexer.Modifiers, indexer.DeclaringType, result),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => Makes(property.Getter, property.Modifiers, property.DeclaringType, result),
            PropertyReferenceExpression { Property: var property } => Makes(property.Getter, property.Modifiers, property.DeclaringType, result),
            ExtensionPropertyAccessExpression { Property: var property } => Makes(property.Getter, property.Modifiers, property.DeclaringType, result),
            _ => null,
        };
    }

    private bool Elements(ArrayLiteralExpression array)
    {
        return array.Elements.All(element => !TaskResult.Awaits(element.Type) || IsMade(element, null, result: false));
    }

    private bool Makes(PropertyAccessor? getter, MemberModifiers modifiers, IMistType? declaring, bool result)
    {
        return getter is { IsAuto: false } && IsRead(modifiers, declaring) && Settled(getter, result, () => getter.ExpressionBody is { } body
            ? IsMade(body, null, result)
            : getter.Body is { } block && Returns(block, block, result));
    }

    private bool Makes(Method called, bool result)
    {
        var method = called.SourceDeclaration ?? called;
        return method.Body is { } body && IsRead(method.Modifiers, method.DeclaringType)
            && (method.Modifiers.IsAsync ? !result || Settled(method, result, () => Returns(body, body, result: false))
                : Settled(method, result, () => Returns(body, body, result)));
    }

    private static bool IsRead(MemberModifiers modifiers, IMistType? declaring)
    {
        return modifiers is { IsRef: false, IsIntrinsic: false, IsClrProjected: false } && declaring is not AbstractType;
    }

    private bool Settled(object member, bool result, Func<bool> answer)
    {
        if(answers.TryGetValue((member, result), out var known))
        {
            return known;
        }

        answers[(member, result)] = false;
        return answers[(member, result)] = answer();
    }

    private bool Returns(Block block, Block root, bool result)
    {
        var returned = BodyWalker.Returned(block, byReference: false).ToList();
        return returned.Count > 0 && returned.TrueForAll(value => IsMade(value, root, result));
    }

    private bool IsMade(Expression value, Block? root, bool result)
    {
        return Operands.Selected(value).All(leaf => leaf switch
        {
            VoidLiteralExpression => true,
            AsyncExpression { IsLift: true } lifted => !result || IsMade(lifted.Operand, root, result: false),
            AsyncExpression spawned => IsMade(spawned.Operand, root, result),
            AsyncBlockExpression block => !result || (root is not null && Returns(block.Body, root, result: false)),
            NewExpression created => !result && !TaskResult.IsTask(created.Type) && Builds(created, root),
            InvocationExpression { Method: { } called } => Makes(called, result),
            LocalReferenceExpression { Local: var local } => root is not null && IsMade(local, root, result),
            _ => OfRead(leaf, result) == true,
        });
    }

    private bool Builds(NewExpression created, Block? root)
    {
        return (created.Constructor is not { } constructor || !ThisEscapes.Leaks(constructor))
            && created.Arguments.Concat(created.Initializer.Select(entry => entry.Value)).All(part => !EndedValues.Owes(part.Type) || IsMade(part, root, result: false));
    }

    private bool IsMade(LocalVariable local, Block root, bool result)
    {
        var survey = FlowGraphs.Shared.SurveyOf(root, isClosure: false);
        return !local.IsRef && !LocalLifetimes.IsRelevant(local.Type) && !survey.Aliased.Contains(local) && !survey.Escaped.Contains(local)
            && survey.Values.TryGetValue(local, out var values) && values.Count > 0
            && Settled(local, result, () => values.TrueForAll(value => IsMade(value, root, result)));
    }
}