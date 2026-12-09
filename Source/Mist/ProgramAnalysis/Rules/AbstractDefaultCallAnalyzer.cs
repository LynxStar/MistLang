using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A default of an abstract with a dependent slot, called or taken as a function on a value whose class implements
/// the abstract at several closings and answers the member at none of them itself (abstract-type-unification
/// Requirement 15.7). The default fills the member once per closing, and the value names no closing, so the call
/// does not say which of them it takes. Through a closing of the abstract the value holds exactly one, and the
/// call is that closing's.
/// </summary>
internal sealed class AbstractDefaultCallAnalyzer : IProgramAnalyzer
{
    public string Id => "abstract-default-call";

    public void Analyze(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            var (method, receiver) = node switch
            {
                InvocationExpression { Method: { Modifiers.IsStatic: false } called } invocation => (called, Receiver(invocation.Receiver)),
                FunctionReferenceExpression { Method: { Modifiers.IsStatic: false } taken } reference => (taken, reference.Receiver),
                _ => (null, null),
            };

            if(method is null)
            {
                continue;
            }

            var held = receiver is null or ThisExpression ? context.OwnerOf(node) ?? receiver?.Type : receiver.Type;

            if(Ambiguous(method, held) is { Count: > 1 } closings)
            {
                var definition = (AbstractType)(method.SourceDeclaration ?? method).DeclaringType!;
                context.Report(
                    ProgramModelDiagnostics.AbstractClosingAmbiguous, ((Expression)node).Node, [(Expression)node],
                    DiagnosticSnapshot.Type(held!), DiagnosticSnapshot.Type(new ConstructedType(definition, definition.TypeParametersList)),
                    new SequenceValue(SlotKind.Type, [.. closings.Select(closing => (SlotValue)DiagnosticSnapshot.Type(closing))], ItemPrefix: "'", ItemSuffix: "'"));
            }
        }
    }

    public static IReadOnlyList<ConstructedType> Ambiguous(Method method, IMistType? held)
    {
        var member = method.SourceDeclaration ?? method;

        if(member is not { Body: not null, DeclaringType: AbstractType definition } || !definition.TypeParametersList.Exists(parameter => parameter.IsDependent)
            || Concrete(held) is not { } concrete)
        {
            return [];
        }

        var closings = ConversionClassifier.ClosingsOf(concrete, definition).DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).ToList();
        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();

        return closings.Count > 1 && closings.Exists(closing => ConformanceAnswers.Method(
                member, TypeSubstitution.ForReceiver(closing), fillers, mappings: null, interner: null, concrete)?.Member is not { } answer
            || ReferenceEquals(answer.SourceDeclaration ?? answer, member))
            ? closings
            : [];
    }

    private static ConcreteType? Concrete(IMistType? type)
    {
        var receiving = type is null ? null : SlotReads.Receiving(type);

        return receiving switch
        {
            ConcreteType concrete => concrete,
            ConstructedType { Definition: ConcreteType concrete } => concrete,
            TypeParameter parameter => parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => Concrete(constraint.ConstraintType)).FirstOrDefault(found => found is not null),
            _ => null,
        };
    }

    private static Expression? Receiver(Expression callee)
    {
        return callee switch
        {
            MethodGroupExpression group => group.Receiver,
            MemberAccessExpression access => access.Receiver,
            _ => null,
        };
    }
}