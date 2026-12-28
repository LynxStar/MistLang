using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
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
/// An extension takes <c>this</c> as that value, unless the call runs a member of the ref struct (<see cref="RunsOwn"/>).
/// </summary>
internal static class RefStructDefaults
{
    public static Use? BoxedBy(CloneDerivation clones, object? selected, IMistType? receiver, IMistType? selectedClosing)
    {
        if(receiver is null || selected is not Method called || QualifiedAnswers.SlotOwner(called) is not { } owner
            || (called.SourceDeclaration ?? called) is not { Body: not null } slot
            || (receiver is ConstructedType constructed ? constructed.Definition : receiver) is not StructType { IsRef: true })
        {
            return null;
        }

        var closing = selectedClosing ?? QualifiedAnswers.Reached(receiver).FirstOrDefault(each => ReferenceEquals(each.Abstract, owner)).Closing;

        return closing is null || QualifiedAnswers.At(clones, receiver, closing, slot) is { Qualified: true } ? null : Boxed(clones, receiver, closing, slot);
    }

    public static Use? Boxed(CloneDerivation clones, IMistType receiver, IMistType closing, Method slot)
    {
        return Boxed(clones, receiver, closing, slot, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    private static Use? Boxed(CloneDerivation clones, IMistType receiver, IMistType closing, Method slot, HashSet<object> visited)
    {
        if(slot.Body is not { } body || !visited.Add(slot))
        {
            return null;
        }

        var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
        var named = RefStructMembers.Named(nodes);
        var captured = nodes.Where(node => node is LambdaExpression or LocalFunctionStatement).SelectMany(Captured).ToHashSet(ReferenceEqualityComparer.Instance);
        var chosen = nodes.OfType<SwitchExpression>().Where(isSelf).SelectMany(choice => choice.Arms).Select(arm => arm.Result);
        var confined = nodes.Select(Confined).OfType<Expression>().Where(isSelf).Concat(chosen).Except(captured, ReferenceEqualityComparer.Instance).ToHashSet(ReferenceEqualityComparer.Instance);

        var boxed = nodes.Where(node => isSelf(Extended(node)) && !RunsOwn(clones, receiver, closing, node, visited)).Select(Extended).FirstOrDefault()
            ?? nodes.OfType<Expression>().FirstOrDefault(self => isSelf(self) && !confined.Contains(self));

        if(boxed is null && nodes.OfType<FunctionReferenceExpression>().FirstOrDefault(group => (group.Receiver is null || isSelf(group.Receiver)) && RefStructPositions.HoldsReceiver(group)) is { } held)
        {
            return new Use(held, held.Type);
        }

        return boxed is not null ? new Use(boxed, closing)
            : nodes.OfType<InvocationExpression>().Where(call => Operands.ReceiverOf(call) is var on && (on is null || isSelf(on)))
                .Select(call => Called(clones, receiver, closing, call, visited)).FirstOrDefault(found => found is not null)
                ?? RefStructMembers.Answering(clones, receiver, nodes, visited);

        bool isSelf(object? value)
        {
            return RefStructMembers.Self(value, named) is not null;
        }
    }

    private static IEnumerable<LocalReferenceExpression> Captured(object function)
    {
        var nodes = BodyWalker.DescendantsAndSelf(function).ToList();
        var bound = RefStructMembers.Bound(nodes).Select(match => match.Local).ToHashSet();

        return nodes.OfType<LocalReferenceExpression>().Where(name => !bound.Contains(name.Local));
    }

    internal static Use? Called(CloneDerivation clones, IMistType receiver, IMistType closing, InvocationExpression call, HashSet<object> visited)
    {
        if(QualifiedAnswers.SlotOwner(call.Method) is not { } owner)
        {
            return null;
        }

        var reached = call.DefaultClosing ?? ConformanceAnalyzer.ReachedTypes([closing], interner: null, conformer: null)
            .FirstOrDefault(each => ReferenceEquals(each.Abstract, owner)).Type;
        if(reached is null || QualifiedAnswers.At(clones, receiver, reached, call.Method!) is not { Member: Method { Body: not null, DeclaringType: AbstractType } answer } found)
        {
            return null;
        }

        return found.Mapping is null && IsFilled(clones, receiver, reached, answer) ? null : Boxed(clones, receiver, found.Mapping is null ? reached : closing, answer, visited);
    }

    private static bool IsFilled(CloneDerivation clones, IMistType receiver, IMistType closing, Method slot)
    {
        var substitution = QualifiedAnswers.Reached(receiver).First(each => ContextKeys.Same(each.Closing, closing)).Substitution;

        return ConformanceAnswers.Method(clones, slot, substitution, [.. ConformanceAnalyzer.Fillers(receiver)], mappings: null, interner: null, receiver) is { Member: { } answer }
            && !ReferenceEquals(answer.SourceDeclaration ?? answer, slot);
    }

    public static bool RunsObjectMember(CloneDerivation clones, InvocationExpression call, IMistType receiver)
    {
        return RefStructs.Is(receiver) && call.Method is { Modifiers.IsStatic: false } called
            && PurityJudge.DefinitionOf(Requirement.Unrefined(receiver)) is StructType { IsIntrinsic: false } own
            && (called.DeclaringType is ClassType
                ? !own.MethodsList.Exists(method => !method.Modifiers.IsStatic && method.Name == called.Name && method.ParametersList.Count == called.ParametersList.Count)
                : called.DeclaringBlock is not null && IsObjectMember(called) && !Answers(clones, own, receiver, call, called, []));
    }

    public static bool IsObjectMember(Method extension)
    {
        return !extension.Modifiers.IsStatic && (extension.Name, extension.ParametersList.Count) is ("ToString", 0) or ("GetHashCode", 0) or ("Equals", 1);
    }

    /// <summary>
    /// Whether a call bound to an extension runs a member the ref struct has. An extension with the shape of the object's
    /// <c>GetHashCode</c> or <c>Equals</c> is called on the instance, where a member of any accessibility comes first.
    /// </summary>
    private static bool RunsOwn(CloneDerivation clones, IMistType receiver, IMistType closing, object node, HashSet<object> visited)
    {
        return node is InvocationExpression { Method: { Modifiers.IsStatic: false } extension } call
            && (extension.Name, extension.ParametersList.Count) is ("GetHashCode", 0) or ("Equals", 1)
            && Answers(clones, receiver, closing, call, extension, visited);
    }

    private static bool Answers(CloneDerivation clones, IMistType receiver, IMistType closing, InvocationExpression call, Method extension, HashSet<object> visited)
    {
        var chain = ConformanceAnalyzer.ReceiverChain(receiver).ToList();
        return chain.Exists(link => link.Type.MethodsList.Exists(method => method.ImplementedClosing is null && takes(method, link.Substitution)))
            || ConformanceAnalyzer.ReachedTypes(chain[0].Type.BaseAbstractTypes.Select(listed => chain[0].Substitution.Apply(listed, interner: null)), interner: null, chain[0].Type, chain[0].Substitution)
                .Any(listed => listed.Abstract.MethodsList.Exists(method => method.Body is not null && takes(method, listed.Substitution)
                    && IsCopied(clones, receiver, listed.Type, method) && Boxed(clones, receiver, listed.Type, method, visited) is null));

        bool takes(Method method, TypeSubstitution substitution)
        {
            return !method.Modifiers.IsStatic && method.Name == extension.Name && method.ParametersList.Count == extension.ParametersList.Count
                && (method.TypeParametersList.Count == extension.TypeParametersList.Count || (method.ParametersList.Count == 1 && extension.TypeParametersList.Count == 0))
                && ArgumentInput.Supplied(method.ParametersList, call.Arguments).All(pair => method.TypeParametersList.Count > 0
                    || Converts(receiver, closing, pair.Value, substitution.Apply(pair.Parameter.Type, interner: null)));
        }
    }

    /// <summary>Whether the ref struct has a member of the default's own name, which is where no other member or default answers it.</summary>
    private static bool IsCopied(CloneDerivation clones, IMistType receiver, IMistType closing, Method slot)
    {
        return QualifiedAnswers.At(clones, receiver, closing, slot) is { Mapping: null, Qualified: false }
            && DefaultSlots.CompetingClosings(clones, receiver, slot, closing).Count <= 1;
    }

    private static bool Converts(IMistType receiver, IMistType closing, Expression given, IMistType taken)
    {
        var substitution = QualifiedAnswers.Reached(receiver).FirstOrDefault(each => ContextKeys.Same(each.Closing, closing)).Substitution ?? TypeSubstitution.Empty;

        return ConversionClassifier.Classify(substitution.Apply(given.Type, interner: null), taken) != ConversionKind.None || ConstantConversion.Fits(given, taken)
            || (given is ImplicitConversionExpression { Operand: var operand } && Converts(receiver, closing, operand, taken));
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
            _ when SourceWrite.Assignment(node)?.Target is ThisExpression self => self,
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

    internal sealed record Use(Expression Self, IMistType Target);
}