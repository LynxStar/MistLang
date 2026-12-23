using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The defaults a ref struct cannot run, because they use <c>this</c> as a value of the abstract, to which a ref struct
/// does not convert (ref-structs Requirement 3.11). Listing the abstract stays legal (3.12), so a call is what is refused,
/// and a default nothing calls is answered without its body. A default that calls such a default on <c>this</c> is one too.
/// </summary>
internal static class RefStructDefaults
{
    public static Use? BoxedBy(object? selected, IMistType? receiver, IMistType? selectedClosing)
    {
        if(receiver is null || selected is not Method called || QualifiedAnswers.SlotOwner(called) is not { } owner
            || (called.SourceDeclaration ?? called) is not { Body: not null } slot
            || (receiver is ConstructedType constructed ? constructed.Definition : receiver) is not StructType { IsRef: true })
        {
            return null;
        }

        var closing = selectedClosing ?? QualifiedAnswers.Reached(receiver).FirstOrDefault(each => ReferenceEquals(each.Abstract, owner)).Closing;

        return closing is null || QualifiedAnswers.At(receiver, closing, slot) is { Qualified: true } ? null : Boxed(receiver, closing, slot);
    }

    public static Use? Boxed(IMistType receiver, IMistType closing, Method slot)
    {
        return Boxed(receiver, closing, slot, []);
    }

    private static Use? Boxed(IMistType receiver, IMistType closing, Method slot, HashSet<Method> visited)
    {
        if(slot.Body is not { } body || !visited.Add(slot))
        {
            return null;
        }

        var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
        var confined = nodes.Select(Confined).OfType<ThisExpression>().ToHashSet(ReferenceEqualityComparer.Instance);

        var boxed = nodes.Select(Extended).OfType<ThisExpression>().FirstOrDefault()
            ?? nodes.OfType<ThisExpression>().FirstOrDefault(self => !confined.Contains(self));

        return boxed is not null ? new Use(boxed, closing)
            : nodes.OfType<InvocationExpression>().Select(call => Called(receiver, closing, call, visited)).FirstOrDefault(found => found is not null);
    }

    private static Use? Called(IMistType receiver, IMistType closing, InvocationExpression call, HashSet<Method> visited)
    {
        if(Operands.ReceiverOf(call) is not (null or ThisExpression) || QualifiedAnswers.SlotOwner(call.Method) is not { } owner)
        {
            return null;
        }

        var reached = call.DefaultClosing ?? ConformanceAnalyzer.ReachedTypes([closing], interner: null, conformer: null)
            .FirstOrDefault(each => ReferenceEquals(each.Abstract, owner)).Type;
        if(reached is null || QualifiedAnswers.At(receiver, reached, call.Method!) is not { Member: Method { Body: not null, DeclaringType: AbstractType } answer } found)
        {
            return null;
        }

        return found.Mapping is null && IsFilled(receiver, reached, answer) ? null : Boxed(receiver, found.Mapping is null ? reached : closing, answer, visited);
    }

    private static bool IsFilled(IMistType receiver, IMistType closing, Method slot)
    {
        var substitution = QualifiedAnswers.Reached(receiver).First(each => ContextKeys.Same(each.Closing, closing)).Substitution;

        return ConformanceAnswers.Method(slot, substitution, [.. ConformanceAnalyzer.Fillers(receiver)], mappings: null, interner: null, receiver) is { Member: { } answer }
            && !ReferenceEquals(answer.SourceDeclaration ?? answer, slot);
    }

    private static Expression? Extended(object node)
    {
        return node switch
        {
            InvocationExpression { Method.ReceiverBlock: not null } call => Operands.ReceiverOf(call),
            FunctionReferenceExpression { Method.ReceiverBlock: not null } reference => reference.Receiver,
            _ => null,
        };
    }

    private static Expression? Confined(object node)
    {
        return node switch
        {
            MemberAccessExpression access => access.Receiver,
            MethodGroupExpression group => group.Receiver,
            FunctionReferenceExpression reference => reference.Receiver,
            IndexExpression index => index.Receiver,
            AssignmentExpression assignment => assignment.Target,
            CloneExpression clone => clone.Source,
            ForEachStatement loop => loop.Collection,
            ExpressionStatement statement => statement.Expression,
            IsPatternExpression { Pattern: TypeTestPattern { Binding: null, Refinement: null } } test => test.Scrutinee,
            IsPatternExpression test when !TestsType(test.Pattern) => test.Scrutinee,
            SwitchExpression choice when !choice.Arms.Any(arm => TestsType(arm.Pattern)) => choice.Scrutinee,
            _ => null,
        };
    }

    private static bool TestsType(Pattern pattern)
    {
        return BodyWalker.DescendantsAndSelf(pattern).Any(node => node is TypeTestPattern);
    }

    internal sealed record Use(ThisExpression Self, IMistType Abstract);
}