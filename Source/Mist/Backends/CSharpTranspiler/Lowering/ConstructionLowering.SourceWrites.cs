using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The writes that may replace a sequence while a query reads it. A write through an abstract's or a CLR base's property reaches
/// every property that answers it. A constructor's own assignment to the object it makes is left out, because it stores the
/// first value, before any query can read the object.
/// </summary>
internal static partial class ConstructionLowering
{
    private static bool IsRepeatable(Expression source, IMistType element, ILookup<object, Expression?> writes)
    {
        return ReadsStorage(source, writes, value => value is not null
            && (HoldsElements(value.Type, element) || HoldsElements(Operands.Unwrapped(value).Type, element)));
    }

    private static bool ReadsStorage(Expression source, ILookup<object, Expression?> writes, Func<Expression?, bool> mayStore)
    {
        var read = Operands.Unwrapped(source);
        var isStored = read switch
        {
            LocalReferenceExpression or ThisExpression or TypeReferenceExpression or FieldReferenceExpression => true,
            PropertyReferenceExpression { Property: var property } => IsAutomatic(property),
            MemberAccessExpression { IsConditional: false, Member: FieldResult } => true,
            MemberAccessExpression { IsConditional: false, Member: PropertyResult { Property: var property } } => IsAutomatic(property),
            _ => false,
        };
        return isStored && (StorageOf(read) is not { } slot || writes[slot].All(mayStore))
            && (read is not MemberAccessExpression access || ReadsStorage(access.Receiver, writes, _ => false));
    }

    private static object? StorageOf(Expression target)
    {
        return Operands.Unwrapped(target) switch
        {
            LocalReferenceExpression { Local: var local } => (object?)local.Parameter ?? local,
            FieldReferenceExpression { Field: var field } => field,
            PropertyReferenceExpression { Property: var property } => property,
            BackingFieldReferenceExpression { Property: var property } => property,
            MemberAccessExpression { Member: FieldResult { Field: var field } } => field,
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => property,
            _ => null,
        };
    }

    private static ILookup<object, Expression?> SlotWrites(ProgramModel.Model.ProgramModel model, bool countsFirst)
    {
        var answers = EmittedSources.Types(model).OfType<ConcreteType>().SelectMany(type => PropertyAnswers(type, model.TypeInterner))
            .ToLookup(answer => answer.Slot, answer => answer.Member, ReferenceEqualityComparer.Instance);
        return EmittedSources.Bodies(model)
            .SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root, body.Member is Constructor, static (node, constructs) =>
                constructs && node is not (LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)))
            .Where(entry => countsFirst || !(entry.State && entry.Node is AssignmentExpression { Target: var target } && IsOwnMember(target)))
            .SelectMany(entry => Writes(entry.Node)).Select(write => (Slot: StorageOf(write.Target), write.Value))
            .Concat(countsFirst ? EmittedSources.Bodies(model).SelectMany(FirstValues) : []).Where(write => write.Slot is not null)
            .SelectMany(write => answers[write.Slot!].Prepend(write.Slot!).Select(slot => (Slot: slot, write.Value)))
            .ToLookup(write => write.Slot, write => write.Value, ReferenceEqualityComparer.Instance);
    }

    private static IEnumerable<(object? Slot, Expression? Value)> FirstValues(SourceRoot body)
    {
        var assigned = BodyWalker.DescendantsAndSelf(body.Root).OfType<ObjectInitializerAssignment>()
            .Select(entry => ((entry.Member as FieldResult)?.Field ?? (object?)(entry.Member as PropertyResult)?.Property, (Expression?)entry.Value));
        var isInitializer = body.Member is Field || (body.Member is Property { Initializer: var initial } && ReferenceEquals(initial, body.Root));
        var initialized = body.Initializes ?? (isInitializer ? body.Member : null);
        return initialized is null ? assigned : assigned.Append((initialized, body.Root as Expression));
    }

    private static IEnumerable<(object Slot, object Member)> PropertyAnswers(ConcreteType type, TypeInterner interner)
    {
        foreach(var fill in NativeSlotFills.Of(type, interner))
        {
            if(fill is { Filler.Member: Property filler, Slot.Member: { } slot })
            {
                yield return (slot, filler);
            }
        }

        var fillers = new Lazy<List<ConformanceAnalyzer.Filler>>(() => [.. ConformanceAnalyzer.Fillers(type)]);
        foreach(var (closing, definition, substitution, conformance) in QualifiedAnswers.Reached(type))
        {
            foreach(var slot in definition.PropertiesList.Where(slot => slot.Setter is not null))
            {
                if(ConformanceAnswers.Property(slot, substitution, fillers.Value, conformance, interner, type, closing)?.Member is { } answer)
                {
                    yield return (slot, answer);
                }
            }
        }
    }

    private static bool IsOwnMember(Expression target)
    {
        return StorageOf(target) is Field { Modifiers.IsStatic: false } or Property { Modifiers.IsStatic: false }
            && Operands.Unwrapped(target) is not MemberAccessExpression { Receiver: not ThisExpression };
    }

    private static IEnumerable<(Expression Target, Expression? Value)> Writes(object node)
    {
        return node switch
        {
            AssignmentExpression assignment => [(assignment.Target, assignment.Value)],
            ReplaceExpression replacement => [(replacement.Slot, replacement.Value)],
            SwapExpression swap => [(swap.Left, null), (swap.Right, null)],
            InvocationExpression { Parameters: { } parameters } call => Referenced(call.Arguments, parameters),
            NewExpression { Constructor.ParametersList: { } parameters } creation => Referenced(creation.Arguments, parameters),
            LocalDeclarationStatement { Local.Referent: { } referent } => [(referent, null)],
            RefRebindStatement rebind => [(rebind.Source, null)],
            ReturnStatement { IsRef: true, Value: { } returned } => [(returned, null)],
            _ => [],
        };
    }

    private static IEnumerable<(Expression Target, Expression? Value)> Referenced(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters)
    {
        return arguments.Zip(parameters).Where(passed => passed.Second.Modifier.IsRef).Select(passed => (passed.First, (Expression?)null));
    }
}