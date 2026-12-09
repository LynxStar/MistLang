using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class AsyncSlotDispatch
{
    private readonly Dictionary<AsyncSlotValue, List<Use>> uses = [];

    public static void EmitBridge(string signature, CSharpWriter writer)
    {
        // CLR conformance requires a member even when Mist never dispatches through this slot.
        writer.WriteLine($"{signature} => throw new global::System.NotSupportedException();");
    }

    public static bool Refused(Model model, DiagnosticBag diagnostics)
    {
        var unavailable = SourceTypes.Of(model).OfType<StructType>()
            .SelectMany(type => AsyncSlotContracts.Answers(type, model.TypeInterner)
                .Where(answer => AsyncStructReceiver.NeedsCell(answer.Member))
                .Select(answer => (Type: type, answer.Slot, answer.Contract))).ToList();
        if(unavailable.Count == 0)
        {
            return false;
        }

        var dispatch = new AsyncSlotDispatch();
        dispatch.CollectUses(model);
        foreach(var (type, slot, contract) in unavailable)
        {
            if(dispatch.FirstUse(type, slot, contract) is { } at)
            {
                AsyncLentLocations.Refuse(slot, at, $"abstract member '{slot.Name}' cannot pass its struct receiver in a storage cell", diagnostics);
                return true;
            }
        }

        return false;
    }

    private void CollectUses(Model model)
    {
        foreach(var closing in model.ConstructorConstraintClosures.Closings.Concat(model.ConstructorConstraintClosures.OpenClosings))
        {
            Record(new(closing.Argument), new(closing.Parameter), closing.Node);
            if(closing.Parameter.DeclaringMethod is { Body: null } || closing.Subject is DeclaredType { Assembly.HasMistSource: false })
            {
                foreach(var bound in closing.Parameter.ConstraintsList.OfType<TypeConstraint>())
                {
                    Record(new(closing.Argument), new(closing.Closing.Apply(bound.ConstraintType, model.TypeInterner)), closing.Node);
                }
            }
        }

        foreach(var type in SourceTypes.Of(model))
        {
            foreach(var target in ValueTargets.Declared(type, model.TypeInterner))
            {
                Record(new(target.From), new(target.To), target.At);
            }
        }

        foreach(var target in SourceTypes.ExtensionsOf(model).SelectMany(ValueTargets.Getters))
        {
            Record(new(target.From), new(target.To), target.At);
        }

        var parameters = AsyncSlotParameters.Of(model);
        foreach(var source in SourceBodies.Of(model))
        {
            CollectBody(source, parameters, model);
        }
    }

    private void CollectBody(SourceRoot source, HashSet<Parameter> parameters, Model model)
    {
        var nodes = BodyWalker.DescendantsAndSelf(source.Root).ToList();
        var values = new AsyncSlotValues(source.Root, nodes, parameters);
        foreach(var node in nodes)
        {
            if(!values.TracksWrite(node))
            {
                foreach(var target in ValueTargets.Of(node, model.TypeInterner))
                {
                    var destination = AsyncSlotParameters.Target(node, target, parameters);
                    var origins = target.Value is { } value ? values.Sources(value) : [new AsyncSlotValue(target.From)];
                    RecordAll(origins, destination, target.At);
                }
            }

            switch(node)
            {
                case AsExpression cast when !AsyncSlotValues.Erased(cast.TargetType):
                    RecordAll(values.Sources(cast.Operand), new(cast.TargetType), cast.Node);
                    break;
                case CastExpression { Operator: null } cast when !AsyncSlotValues.Erased(cast.TargetType):
                    RecordAll(values.Sources(cast.Operand), new(cast.TargetType), cast.Node);
                    break;
                case ImplicitConversionExpression { Operator: null } cast when !AsyncSlotValues.Erased(cast.TargetType):
                    RecordAll(values.Sources(cast.Operand), new(cast.TargetType), cast.Node);
                    break;
                case LocalReferenceExpression { IsNarrowed: true } local:
                    RecordAll(values.Sources(local, beforeNarrowing: true), new(local.Type), local.Node);
                    break;
                case IsPatternExpression test:
                    foreach(var origin in values.Sources(test.Scrutinee))
                    {
                        PatternBindings(origin, test.Pattern);
                    }

                    break;
                case SwitchExpression selection:
                    foreach(var arm in selection.Arms)
                    {
                        foreach(var origin in values.Sources(selection.Scrutinee))
                        {
                            PatternBindings(origin, arm.Pattern);
                        }
                    }

                    break;
                case InvocationExpression { Method: { } method } call:
                    Dispatch(Operands.ReceiverOf(call)?.Type ?? source.Owner, method, call.Node);
                    break;
                case FunctionReferenceExpression reference:
                    Dispatch(reference.Receiver?.Type ?? source.Owner, reference.Method, reference.Node);
                    break;
                case ForEachStatement loop:
                    Dispatch(loop.Collection.Type, loop.GetEnumerator, loop.Collection.Node);
                    Dispatch(loop.GetEnumerator?.ReturnType, loop.MoveNext, loop.Collection.Node);
                    break;
                case NewExpression creation:
                    foreach(var entry in creation.Initializer)
                    {
                        Dispatch(creation.Type, entry.Add, entry.Node);
                    }

                    break;
            }
        }
    }

    private void PatternBindings(AsyncSlotValue source, Pattern pattern)
    {
        if(pattern.Binding is { } binding)
        {
            Record(source, new(binding.Type), pattern.Node);
        }

        switch(pattern)
        {
            case PropertyPattern properties:
                foreach(var member in properties.Subpatterns)
                {
                    PatternBindings(new(member.MemberType), member.Pattern);
                }

                break;
            case TuplePattern tuple when tuple.NarrowedType is ITupleType shape:
                foreach(var (element, type) in tuple.Elements.Zip(shape.ElementTypes))
                {
                    PatternBindings(new(type), element);
                }

                break;
            case ListPattern list:
                foreach(var element in list.Elements)
                {
                    if(element is { Subpattern: { } part, ScrutineeType: { } type })
                    {
                        PatternBindings(new(type), part);
                    }
                }

                break;
            default:
                foreach(var nested in BodyWalker.ChildrenOf(pattern).OfType<Pattern>())
                {
                    PatternBindings(source, nested);
                }

                break;
        }
    }

    private void RecordAll(IEnumerable<AsyncSlotValue> origins, AsyncSlotValue target, SyntaxNode? at)
    {
        foreach(var origin in origins)
        {
            Record(origin, target, at);
        }
    }

    private void Record(AsyncSlotValue origin, AsyncSlotValue to, SyntaxNode? at, Method? called = null)
    {
        if(origin.Type is ITupleType sourceTuple && to.Type is ITupleType targetTuple)
        {
            foreach(var (source, target) in sourceTuple.ElementTypes.Zip(targetTuple.ElementTypes))
            {
                Record(new(source), new(target), at);
            }

            return;
        }

        origin = origin with { Type = Definition(origin.Type) };
        to = to with { Type = OptionalUnion.InnerType(to.Type) ?? to.Type };
        if(at is null || (called is null && (origin == to || !MayHoldStruct(Definition(to.Type)))))
        {
            return;
        }

        if(!uses.TryGetValue(origin, out var sites))
        {
            uses[origin] = sites = [];
        }

        sites.Add(new Use(to, at, called));
    }

    private void Dispatch(IMistType? receiver, Method? method, SyntaxNode at)
    {
        if(receiver is not null && method is { DeclaringType: AbstractType })
        {
            Record(new(receiver), new(receiver), at, AsyncPromotion.Declaration(method));
        }
    }

    private SyntaxNode? FirstUse(StructType type, Method slot, IMistType contract)
    {
        var pending = new Queue<AsyncSlotValue>();
        var visited = new HashSet<AsyncSlotValue> { new(type) };
        pending.Enqueue(new(type));
        while(pending.TryDequeue(out var current))
        {
            foreach(var use in uses.GetValueOrDefault(current) ?? [])
            {
                if(Definition(use.Target.Type) is AbstractType
                    ? MatchesContract(use.Target.Type, slot, contract) && (use.Called is null || ReferenceEquals(use.Called, slot))
                    : ReferenceEquals(use.Called, slot))
                {
                    return use.At;
                }

                var next = use.Target with { Type = Definition(use.Target.Type) };
                if(use.Called is null && visited.Add(next))
                {
                    pending.Enqueue(next);
                }
            }
        }

        return null;
    }

    private static bool MatchesContract(IMistType target, Method slot, IMistType contract)
    {
        return AbstractInheritance.Reached([target], interner: null).Any(entry => ReferenceEquals(entry.Definition, slot.DeclaringType)
            && (ContextKeys.IsOpen(contract) || ContextKeys.IsOpen(entry.Type) || SlotSignatures.Agree(entry.Type, contract)));
    }

    private static IMistType Definition(IMistType type)
    {
        return PurityJudge.DefinitionOf(OptionalUnion.InnerType(type) ?? type);
    }

    private static bool MayHoldStruct(IMistType type)
    {
        return type is TypeParameter or AbstractType or UnionType || AsyncSlotValues.Erased(type);
    }

    private sealed record Use(AsyncSlotValue Target, SyntaxNode At, Method? Called);
}