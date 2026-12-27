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

    public static bool Yields(FlowGraphs flowGraphs, Expression read)
    {
        return new YieldedReads().OfRead(flowGraphs, read, result: false) == true;
    }

    public static bool SharesResult(FlowGraphs flowGraphs, Expression read)
    {
        return TaskResult.Awaits(read.Type) && new YieldedReads().OfRead(flowGraphs, read, result: true) == false;
    }

    private bool? OfRead(FlowGraphs flowGraphs, Expression read, bool result)
    {
        return read switch
        {
            ArrayLiteralExpression array => !result && Elements(flowGraphs, array),
            BinaryExpression { Operator: { } called } => Makes(flowGraphs, called, result),
            UnaryExpression { Operator: { } called } => Makes(flowGraphs, called, result),
            IndexExpression { Slice.Method: { } sliced } => Makes(flowGraphs, sliced, result),
            IndexExpression index when(index.Slice?.Indexer ?? index.Indexer ?? index.FromEnd?.Indexer) is { } indexer
                => Makes(flowGraphs, indexer.Getter, indexer.Modifiers, indexer.DeclaringType, result),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => Makes(flowGraphs, property.Getter, property.Modifiers, property.DeclaringType, result),
            PropertyReferenceExpression { Property: var property } => Makes(flowGraphs, property.Getter, property.Modifiers, property.DeclaringType, result),
            ExtensionPropertyAccessExpression { Property: var property } => Makes(flowGraphs, property.Getter, property.Modifiers, property.DeclaringType, result),
            _ => null,
        };
    }

    private bool Elements(FlowGraphs flowGraphs, ArrayLiteralExpression array)
    {
        return array.Elements.All(element => !TaskResult.Awaits(element.Type) || IsMade(flowGraphs, element, null, result: false));
    }

    private bool Makes(FlowGraphs flowGraphs, PropertyAccessor? getter, MemberModifiers modifiers, IMistType? declaring, bool result)
    {
        return getter is { IsAuto: false } && IsRead(modifiers, declaring) && Settled(getter, result, () => getter.ExpressionBody is { } body
            ? IsMade(flowGraphs, body, null, result)
            : getter.Body is { } block && Returns(flowGraphs, block, block, result));
    }

    private bool Makes(FlowGraphs flowGraphs, Method called, bool result)
    {
        var method = called.SourceDeclaration ?? called;
        return method.Body is { } body && IsRead(method.Modifiers, method.DeclaringType)
            && (method.Modifiers.IsAsync ? !result || Settled(method, result, () => Returns(flowGraphs, body, body, result: false))
                : Settled(method, result, () => Returns(flowGraphs, body, body, result)));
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

    private bool Returns(FlowGraphs flowGraphs, Block block, Block root, bool result)
    {
        var returned = BodyWalker.Returned(block, byReference: false).ToList();
        return returned.Count > 0 && returned.TrueForAll(value => IsMade(flowGraphs, value, root, result));
    }

    private bool IsMade(FlowGraphs flowGraphs, Expression value, Block? root, bool result)
    {
        return Operands.Selected(value).All(leaf => leaf switch
        {
            VoidLiteralExpression => true,
            AsyncExpression { IsLift: true } lifted => !result || IsMade(flowGraphs, lifted.Operand, root, result: false),
            AsyncExpression spawned => IsMade(flowGraphs, spawned.Operand, root, result),
            AsyncBlockExpression block => !result || (root is not null && Returns(flowGraphs, block.Body, root, result: false)),
            NewExpression created => !result && !TaskResult.IsTask(created.Type) && Builds(flowGraphs, created, root),
            InvocationExpression { Method: { } called } => Makes(flowGraphs, called, result),
            LocalReferenceExpression { Local: var local } => root is not null && IsMade(flowGraphs, local, root, result),
            _ => OfRead(flowGraphs, leaf, result) == true,
        });
    }

    private bool Builds(FlowGraphs flowGraphs, NewExpression created, Block? root)
    {
        return (created.Constructor is not { } constructor || !flowGraphs.ReceiverEscapes.Leaks(constructor))
            && created.Arguments.Concat(created.Initializer.Select(entry => entry.Value)).All(part => !EndedValues.Owes(flowGraphs, part.Type) || IsMade(flowGraphs, part, root, result: false));
    }

    private bool IsMade(FlowGraphs flowGraphs, LocalVariable local, Block root, bool result)
    {
        var survey = flowGraphs.SurveyOf(root, isClosure: false);
        return !local.IsRef && !LocalLifetimes.IsRelevant(flowGraphs, local.Type) && !survey.Aliased.Contains(local) && !survey.Escaped.Contains(local)
            && survey.Values.TryGetValue(local, out var values) && values.Count > 0
            && Settled(local, result, () => values.TrueForAll(value => IsMade(flowGraphs, value, root, result)));
    }
}