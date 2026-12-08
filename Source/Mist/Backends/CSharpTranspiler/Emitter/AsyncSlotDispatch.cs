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
    private readonly Dictionary<IMistType, List<Use>> uses = [];

    public static void EmitBridge(string signature, CSharpWriter writer)
    {
        // CLR conformance requires a member even when Mist never dispatches through this slot.
        writer.WriteLine($"{signature} => throw new global::System.NotSupportedException();");
    }

    public static bool Refused(Model model, DiagnosticBag diagnostics)
    {
        var unavailable = SourceTypes.Of(model).OfType<StructType>()
            .Where(type => type.BaseAbstractTypes.Count > 0 || type.ConformancesList.Count > 0)
            .SelectMany(type => ContextCalls.Answers(type, model.TypeInterner)
                .Where(answer => AsyncStructReceiver.NeedsCell(answer.Answer.Member))
                .Select(answer => (Type: type, answer.Slot, Contract: answer.Answer.Target.Apply(RespelledGroups.OpenOwner(answer.Abstract), model.TypeInterner)))).ToList();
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
            Record(closing.Argument, closing.Parameter, closing.Node);
            if(closing.Parameter.DeclaringMethod is { Body: null } || closing.Subject is DeclaredType { Assembly.HasMistSource: false })
            {
                foreach(var bound in closing.Parameter.ConstraintsList.OfType<TypeConstraint>())
                {
                    Record(closing.Argument, closing.Closing.Apply(bound.ConstraintType, model.TypeInterner), closing.Node);
                }
            }
        }

        foreach(var type in SourceTypes.Of(model))
        {
            foreach(var target in ValueTargets.Declared(type, model.TypeInterner))
            {
                Record(target.From, target.To, target.At);
            }
        }

        foreach(var target in SourceTypes.ExtensionsOf(model).SelectMany(ValueTargets.Getters))
        {
            Record(target.From, target.To, target.At);
        }

        foreach(var source in SourceBodies.Of(model))
        {
            var nodes = BodyWalker.DescendantsAndSelf(source.Root).ToList();
            var values = new AsyncSlotValues(nodes);
            foreach(var node in nodes)
            {
                if(node is not LocalDeclarationStatement declaration || !values.Tracks(declaration.Local))
                {
                    foreach(var target in ValueTargets.Of(node, model.TypeInterner))
                    {
                        Record(target.Value is { } value ? values.Source(value) : target.From, target.To, target.At);
                    }
                }

                switch(node)
                {
                    case AsExpression cast when !AsyncSlotValues.Erased(cast.TargetType):
                        Record(values.Source(cast.Operand), cast.TargetType, cast.Node);
                        break;
                    case CastExpression { Operator: null } cast when !AsyncSlotValues.Erased(cast.TargetType):
                        Record(values.Source(cast.Operand), cast.TargetType, cast.Node);
                        break;
                    case ImplicitConversionExpression { Operator: null } cast when !AsyncSlotValues.Erased(cast.TargetType):
                        Record(values.Source(cast.Operand), cast.TargetType, cast.Node);
                        break;
                    case LocalReferenceExpression { IsNarrowed: true } local:
                        Record(values.Tracks(local.Local) ? values.Source(local) : local.Local.Type, local.Type, local.Node);
                        break;
                    case IsPatternExpression test:
                        PatternBindings(values.Source(test.Scrutinee), test.Pattern);
                        break;
                    case SwitchExpression selection:
                        foreach(var arm in selection.Arms)
                        {
                            PatternBindings(values.Source(selection.Scrutinee), arm.Pattern);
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
    }

    private void PatternBindings(IMistType source, Pattern pattern)
    {
        if(pattern.Binding is { } binding)
        {
            Record(source, binding.Type, pattern.Node);
        }

        switch(pattern)
        {
            case PropertyPattern properties:
                foreach(var member in properties.Subpatterns)
                {
                    PatternBindings(member.MemberType, member.Pattern);
                }

                break;
            case TuplePattern tuple when tuple.NarrowedType is ITupleType shape:
                foreach(var (element, type) in tuple.Elements.Zip(shape.ElementTypes))
                {
                    PatternBindings(type, element);
                }

                break;
            case ListPattern list:
                foreach(var element in list.Elements)
                {
                    if(element is { Subpattern: { } part, ScrutineeType: { } type })
                    {
                        PatternBindings(type, part);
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

    private void Record(IMistType from, IMistType to, SyntaxNode? at, Method? called = null)
    {
        if(from is ITupleType sourceTuple && to is ITupleType targetTuple)
        {
            foreach(var (source, target) in sourceTuple.ElementTypes.Zip(targetTuple.ElementTypes))
            {
                Record(source, target, at);
            }

            return;
        }

        from = Definition(from);
        to = OptionalUnion.InnerType(to) ?? to;
        if(at is null || (called is null && (ReferenceEquals(from, to) || !MayHoldStruct(Definition(to)))))
        {
            return;
        }

        if(!uses.TryGetValue(from, out var sites))
        {
            uses[from] = sites = [];
        }

        sites.Add(new Use(to, at, called));
    }

    private void Dispatch(IMistType? receiver, Method? method, SyntaxNode at)
    {
        if(receiver is not null && method is { DeclaringType: AbstractType })
        {
            Record(receiver, receiver, at, AsyncPromotion.Declaration(method));
        }
    }

    private SyntaxNode? FirstUse(StructType type, Method slot, IMistType contract)
    {
        var pending = new Queue<IMistType>();
        var visited = new HashSet<IMistType> { type };
        pending.Enqueue(type);
        while(pending.TryDequeue(out var current))
        {
            foreach(var use in uses.GetValueOrDefault(current) ?? [])
            {
                if(Definition(use.Target) is AbstractType
                    ? MatchesContract(use.Target, slot, contract) && (use.Called is null || ReferenceEquals(use.Called, slot))
                    : ReferenceEquals(use.Called, slot))
                {
                    return use.At;
                }

                if(use.Called is null && visited.Add(Definition(use.Target)))
                {
                    pending.Enqueue(Definition(use.Target));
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

    private sealed record Use(IMistType Target, SyntaxNode At, Method? Called);
}