using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A call or function reference can reach several answers of an abstract member with a dependent slot
/// (abstract-type-unification Requirement 15.7). A concrete receiver can supply one member for all its
/// closings. Through a closing of the declaring abstract the value holds that closing's answer, while
/// an inheriting abstract can reach the declaration at several distinct closings. Rivals also checks
/// defaults declared by different abstracts that the concrete receiver reaches (14.10).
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

            if((Ambiguous(method, held) is { Count: > 1 } ambiguous ? ambiguous : Rivals(method, held)) is { Count: > 1 } closings)
            {
                var definition = (AbstractType)(method.SourceDeclaration ?? method).DeclaringType!;
                var expression = (Expression)node;
                var refused = expression is InvocationExpression call ? call.Receiver : expression;
                context.Refuse(
                    refused, ProgramModelDiagnostics.AbstractClosingAmbiguous, [expression],
                    DiagnosticSnapshot.Type(held!), DiagnosticSnapshot.Type(new ConstructedType(definition, definition.TypeParametersList)),
                    new SequenceValue(SlotKind.Type, [.. closings.Select(closing => (SlotValue)DiagnosticSnapshot.Type(closing))], ItemPrefix: "'", ItemSuffix: "'"));
            }
        }
    }

    public static IReadOnlyList<ConstructedType> Ambiguous(Method method, IMistType? held)
    {
        var member = method.SourceDeclaration ?? method;

        if(member.DeclaringType is not AbstractType definition || !Dependent(definition))
        {
            return [];
        }

        if(InheritedClosings(held, definition) is { Count: > 1 } inherited)
        {
            return inherited;
        }

        if(member.Body is null || Concrete(held) is not { } concrete)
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

    private static IReadOnlyList<ConstructedType> InheritedClosings(IMistType? held, AbstractType definition)
    {
        var receiver = held is null ? null : SlotReads.Receiving(held);

        if(receiver is TypeParameter parameter)
        {
            return parameter.ConstraintsList.OfType<TypeConstraint>()
                .Select(constraint => InheritedClosings(constraint.ConstraintType, definition))
                .FirstOrDefault(closings => closings.Count > 1) ?? [];
        }

        if(receiver is null || Definition(receiver) is not AbstractType derived || ReferenceEquals(derived, definition))
        {
            return [];
        }

        var closings = ConversionClassifier.ClosingsOf(receiver, definition)
            .DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).ToList();
        return closings.Count > 1 ? closings : [];
    }

    public static IReadOnlyList<IMistType> Rivals(Method method, IMistType? held)
    {
        var member = method.SourceDeclaration ?? method;

        if(member is not { Body: not null, DeclaringType: AbstractType definition } || Concrete(held) is not { } concrete)
        {
            return [];
        }

        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();
        var defaulted = Abstracts(concrete).Where(closing => ReferenceEquals(Definition(closing), definition) && Defaults(member, closing, fillers, concrete)).ToList();

        if(defaulted.Count == 0)
        {
            return [];
        }

        var rivals = Abstracts(concrete).Where(closing => Definition(closing) is AbstractType other && !ReferenceEquals(other, definition))
            .Where(closing => ((AbstractType)Definition(closing)).MethodsList.Exists(rival => rival is { Body: not null, Modifiers.IsStatic: false } && rival.Name == member.Name
                && Coincide(member, defaulted[0], rival, closing) && Defaults(rival, closing, fillers, concrete)))
            .ToList();

        return rivals.Count > 0 && (Dependent(definition) || rivals.Exists(rival => Dependent(Definition(rival))))
            ? [.. defaulted, .. rivals]
            : [];
    }

    private static bool Defaults(Method member, IMistType closing, List<ConformanceAnalyzer.Filler> fillers, ConcreteType concrete)
    {
        return ConformanceAnswers.Method(member, TypeSubstitution.ForReceiver(closing as ConstructedType), fillers, mappings: null, interner: null, concrete)?.Member is not { } answer
            || ReferenceEquals(answer.SourceDeclaration ?? answer, member);
    }

    private static bool Coincide(Method member, IMistType closing, Method rival, IMistType rivalClosing)
    {
        var own = TypeSubstitution.ForReceiver(closing as ConstructedType);
        var other = TypeSubstitution.ForReceiver(rivalClosing as ConstructedType).Extend(TypeSubstitution.ForMethod(rival, [.. member.TypeParametersList]));

        return member.ParametersList.Count == rival.ParametersList.Count && member.TypeParametersList.Count == rival.TypeParametersList.Count
            && member.ParametersList.Zip(rival.ParametersList).All(pair => own.Apply(pair.First.Type, interner: null).FullyQualifiedName == other.Apply(pair.Second.Type, interner: null).FullyQualifiedName);
    }

    private static bool Dependent(IMistType definition)
    {
        return definition is AbstractType { TypeParametersList: var parameters } && parameters.Exists(parameter => parameter.IsDependent);
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static List<IMistType> Abstracts(ConcreteType type)
    {
        var found = new List<IMistType>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<IMistType>([type]);

        while(pending.TryDequeue(out var from))
        {
            foreach(var wider in ConversionRelation.Bases(from))
            {
                if(!visited.Add(wider.FullyQualifiedName))
                {
                    continue;
                }

                if(Definition(wider) is AbstractType)
                {
                    found.Add(wider);
                }

                pending.Enqueue(wider);
            }
        }

        return found;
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