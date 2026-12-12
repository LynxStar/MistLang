using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Walk structurally: a readonly block suspends constructor privileges part-way through a body
/// (readonly-contexts Requirement 11.13). Constructors can assign their instance fields and call readonly
/// setters; a readonly setter can write its backing field. <see cref="Origins"/> also permits writes and
/// local calls on owned values (purity Requirement 11). <see cref="PurityInference"/> alone supplies
/// readonly/local promises. <see cref="PurityAnalyzer"/> checks the effect promises of pure and local readonly
/// bodies. The restrictions on readonly storage apply inside either kind of body.
/// </summary>
internal sealed partial class ReadonlyAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var inference = new PurityInference(context);
        var promises = new FormatPromises();

        foreach(var root in context.Bodies)
        {
            var frame = Frame.For(root);
            Walk(root.Root, frame, context, inference, promises);

            if(frame.IsReadonly)
            {
                JudgeExits(root.Root, root.Member, frame, context, inference);
            }
        }

        JudgeClosings(context, inference, promises);
    }

    private static void Walk(
        object node, Frame frame, AnalysisContext context, PurityInference inference, FormatPromises promises,
        object? judged = null, Expression? scrutinee = null)
    {
        if(node is Block { IsReadonly: true } block)
        {
            var entered = frame.InsideReadonlyBlock();

            if(entered.IsReadonly && !frame.IsReadonly)
            {
                JudgeExits(block, member: null, entered, context, inference);
            }

            frame = entered;
        }

        if(ReadonlyStorage.Defers(node))
        {
            frame = frame.Deferred();
        }

        if(!ReferenceEquals(node, judged))
        {
            Judge(node, frame, context, inference, promises, scrutinee);
        }

        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            Walk(child, frame, context, inference, promises,
                node is AssignmentExpression assignment && Exchanges.TakeOf(assignment) is { } take ? take : judged,
                ReadonlyLocalReceivers.PatternReceiver(node, child, scrutinee));
        }
    }

    private static void JudgeExits(object root, object? member, Frame frame, AnalysisContext context, PurityInference inference)
    {
        foreach(var exit in PurityJudge.ExitDrops(root, member))
        {
            if(!inference.IsReadonly(exit.Drop) && !inference.Of(exit.Drop).Local)
            {
                context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, exit.At, [], new NameValue(exit.Drop.Name), new NameValue(frame.Describe()));
            }
        }
    }

    private static void Judge(
        object node, Frame frame, AnalysisContext context, PurityInference inference, FormatPromises promises, Expression? scrutinee)
    {
        promises.Observe(node);

        if(frame.IsReadonly)
        {
            JudgeTriggers(node, frame, context, inference, promises);
        }
        else if(node is Expression formatted)
        {
            JudgeFormatting(formatted, frame, context, inference, promises);
        }

        if(ReadonlyLocalReceivers.MutableImplicitCall(node, scrutinee, inference.IsReadonly, inference.IsReadonlyGetter, inference.IsReadonlyGetter) is { } implicitCall)
        {
            var expression = node is ForEachStatement loop ? loop.Collection : node as Expression;
            var at = node switch
            {
                Pattern pattern => pattern.Node,
                PropertySubpattern subpattern => subpattern.Node,
                _ => expression!.Node,
            };

            context.Report(implicitCall.Diagnostic, at, expression is null ? [] : [expression],
                new NameValue(implicitCall.Member), new NameValue(implicitCall.Receiver));
            return;
        }

        JudgeCounted(node, frame, context, inference);

        switch(node)
        {
            case AssignmentExpression assignment when Exchanges.TakeOf(assignment) is { } take:
                JudgeExchange([(assignment.Target, assignment.Value), .. Exchanges.Stores(take)], frame, context, inference);
                break;

            case AssignmentExpression assignment:
                foreach(var (target, value) in Deconstructions.Pairs(assignment))
                {
                    JudgeAssignment(target, value, frame, context, inference);
                }

                break;

            case SwapExpression or ReplaceExpression:
                JudgeExchange(Exchanges.Stores(node), frame, context, inference);
                break;

            case CompoundAssignmentExpression compound:
                if(compound.Operator is { Modifiers.IsIntrinsic: false } compoundOperator && frame.IsReadonly && !inference.IsReadonly(compoundOperator))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, compound.Node, [compound],
                        new NameValue($"operator {compoundOperator.Symbol}"), new NameValue(frame.Describe()));
                }

                JudgeAssignment(compound.Target, compound, frame, context, inference);
                break;

            case ObjectInitializerAssignment { IsTargetFailed: false } entry when frame.IsReadonly:
                JudgeEntry(entry, frame, context, inference);
                break;

            case Expression expression when expression is InvocationExpression or IndexExpression { Slice.Method: not null }
                && ReadonlyLocalReceivers.MutableCall(expression, inference.IsReadonly) is { } localCall:
                context.Report(
                    localCall.Diagnostic, expression.Node, [expression],
                    new NameValue(localCall.Member), new NameValue(localCall.Receiver));
                break;

            case Expression expression when expression is MemberAccessExpression { Member: PropertyResult } or ExtensionPropertyAccessExpression or IndexExpression
                && ReadonlyLocalReceivers.MutableGetter(expression, context.DirectionOf(expression), inference.IsReadonlyGetter, inference.IsReadonlyGetter) is { } localGetter:
                context.Report(
                    localGetter.Diagnostic, expression.Node, [expression],
                    new NameValue(localGetter.Member), new NameValue(localGetter.Receiver));
                break;

            case InvocationExpression { Method: null } call when frame.IsReadonly:
                if(call.Receiver.Type is not IFunctionType { IsPure: true }
                    && !(call.Receiver is LocalReferenceExpression { Local: var holder } && frame.Origins.LambdaHeldBy(holder) is { } held && inference.Of(held).Readonly))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, call.Node, [call],
                        new NameValue(call.Receiver is LocalReferenceExpression named ? named.Local.Name : "the function value"), new NameValue(frame.Describe()));
                }

                break;

            case InvocationExpression invocation when frame.IsReadonly:
                var mutable = invocation.Method is { } callee && !inference.IsReadonly(callee) && !frame.CallsLocalOnOwn(invocation, callee, inference)
                    ? callee
                    : ElementComparisons.Of(invocation, out _)?.FirstOrDefault(compared => !inference.IsReadonly(compared));

                if(mutable is not null)
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, invocation.Node, [invocation],
                        new NameValue(mutable.Name), new NameValue(frame.Describe()));
                }

                break;

            case ForEachStatement loop when frame.IsReadonly:
                JudgeLoop(loop, frame, context, inference);
                break;

            case InvocationExpression { Receiver: MemberAccessExpression { Receiver: var receiver } } call
                when call.Method is { } reached
                    && ReadonlyParameterReceivers.RootOf(receiver) is { Local.Parameter.Modifier.IsRef: false } through
                    && !inference.IsReadonly(reached):
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, call.Node, [call],
                    new NameValue(reached.Name), new NameValue(ReadonlyParameterReceivers.Describe(receiver, through)));
                break;

            case IndexExpression { Slice.Method: { } sliceMethod } sliced
                when !frame.IsReadonly
                    && ReadonlyParameterReceivers.RootOf(sliced.Receiver) is { Local.Parameter.Modifier.IsRef: false } through
                    && !inference.IsReadonly(sliceMethod):
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, sliced.Node, [sliced],
                    new NameValue(sliceMethod.Name), new NameValue(ReadonlyParameterReceivers.Describe(sliced.Receiver, through)));
                break;

            case IndexExpression { Indexer: { } indexer } read when frame.IsReadonly && context.DirectionOf(node).HasFlag(AccessDirection.Read):
                if(!inference.IsReadonlyGetter(indexer) && !frame.LocalOnOwn(indexer.Getter, indexer.Modifiers, read, inference))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, read.Node, [read],
                        new NameValue("this[]"), new NameValue(frame.Describe()));
                }

                break;

            case BinaryExpression { Operator: { Modifiers.IsIntrinsic: false } binaryOperator } binary
                when frame.IsReadonly && !inference.IsReadonly(binaryOperator):
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, binary.Node, [binary],
                    new NameValue($"operator {binaryOperator.Symbol}"), new NameValue(frame.Describe()));
                break;

            case BinaryExpression { Operator: null } comparison
                when frame.IsReadonly && ElementComparisons.OfAnonymous(comparison)?.FirstOrDefault(compared => !inference.IsReadonly(compared)) is { } comparing:
                context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, comparison.Node, [comparison], new NameValue(comparing.Name), new NameValue(frame.Describe()));
                break;

            case UnaryExpression { Operator: { Modifiers.IsIntrinsic: false } unaryOperator } unary
                when frame.IsReadonly && !inference.IsReadonly(unaryOperator):
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, unary.Node, [unary],
                    new NameValue($"operator {unaryOperator.Symbol}"), new NameValue(frame.Describe()));
                break;

            case CastExpression { Operator: { Modifiers.IsIntrinsic: false } conversion } cast
                when frame.IsReadonly && !inference.IsReadonly(conversion):
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, cast.Node, [cast],
                    new NameValue($"operator {TypeDisplay.Mist(conversion.TargetType)}"), new NameValue(frame.Describe()));
                break;

            case ImplicitConversionExpression { Operator: { Modifiers.IsIntrinsic: false } conversion } converted
                when frame.IsReadonly && !inference.IsReadonly(conversion):
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, converted.Node, [converted],
                    new NameValue($"operator {TypeDisplay.Mist(conversion.TargetType)}"), new NameValue(frame.Describe()));
                break;

            case CloneExpression { CopiesOwnedFields: false } clone when frame.IsReadonly:
                if(PurityJudge.CloneOf(clone.Type) is { } copied && !inference.IsReadonly(copied) && !frame.LocalOn(clone.Source, copied, inference))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, clone.Node, [clone],
                        new NameValue(copied.Name), new NameValue(frame.Describe()));
                }

                break;

            case DefaultExpression fallback when frame.IsReadonly && PurityJudge.DefaultsTypeParameter(fallback):
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextAllocatesMutable, fallback.Node, [fallback],
                    DiagnosticSnapshot.Type(fallback.Type), new NameValue(frame.Describe()));
                break;

            case NewExpression allocation when frame.IsReadonly:
                if(!AllocatesReadonly(allocation, inference))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.ReadonlyContextAllocatesMutable, allocation.Node, [allocation],
                        DiagnosticSnapshot.Type(allocation.Type), new NameValue(frame.Describe()));
                }

                break;

            case PropertyReferenceExpression read when frame.IsReadonly && context.DirectionOf(node).HasFlag(AccessDirection.Read):
                JudgeGetter(read.Property, read, frame, context, inference);
                break;

            case MemberAccessExpression { Member: PropertyResult { Property: { } accessed } } access
                when frame.IsReadonly && context.DirectionOf(node).HasFlag(AccessDirection.Read):
                JudgeGetter(accessed, access, frame, context, inference);
                break;

            case ExtensionPropertyAccessExpression extension when frame.IsReadonly && context.DirectionOf(node).HasFlag(AccessDirection.Read):
                JudgeGetter(extension.Property, extension, frame, context, inference);
                break;

            case PropertySubpattern { IsMemberFailed: false, Member: PropertyResult { Property: { } tested } } subpattern when frame.IsReadonly:
                if(!inference.IsReadonlyGetter(tested))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, subpattern.Node, [],
                        new NameValue(tested.Name), new NameValue(frame.Describe()));
                }

                break;
        }
    }

    private static void JudgeTriggers(object node, Frame frame, AnalysisContext context, PurityInference inference, FormatPromises promises)
    {
        if(node is not Expression at)
        {
            return;
        }

        foreach(var trigger in TypeInitializer.TriggeredBy(node))
        {
            if(trigger.Type is ConcreteType or EnumType
                && TypeInitializer.Of(trigger.Type) is var initializer
                && !initializer.NotRunBy(trigger, frame.ScopeType())
                && !inference.Of(initializer).Readonly)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, at.Node, [at],
                    new NameValue($"the static initializers of {trigger.Type.Name}"), new NameValue(frame.Describe()));
                return;
            }
        }

        JudgeFormatting(at, frame, context, inference, promises);
    }

    private static void JudgeCounted(object node, Frame frame, AnalysisContext context, PurityInference inference)
    {
        if(!frame.IsReadonly)
        {
            return;
        }

        if(node is IndexExpression { FromEnd.Count: { } count } fromEnd)
        {
            JudgeGetter(count, fromEnd, frame, context, inference);
        }

        if(node is IndexExpression { Slice: { } slice } sliced)
        {
            JudgeGetter(slice.Count, sliced, frame, context, inference);

            if(slice.Method is { } method && !inference.IsReadonly(method) && !frame.LocalOn(sliced.Receiver, method, inference))
            {
                context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, sliced.Node, [sliced], new NameValue(method.Name), new NameValue(frame.Describe()));
            }
        }

        if(node is ListPattern list && MutableRead(list, inference) is { } mutable)
        {
            context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, list.Node, [], new NameValue(mutable), new NameValue(frame.Describe()));
        }
    }

    private static string? MutableRead(ListPattern list, PurityInference inference)
    {
        if(list.Reads is { } reads)
        {
            if(!inference.IsReadonlyGetter(reads.Count))
            {
                return reads.Count.Name;
            }

            if(!inference.IsReadonlyGetter(reads.Indexer))
            {
                return "this[]";
            }
        }

        return list.Slice switch
        {
            { Indexer: { } indexer } when !inference.IsReadonlyGetter(indexer) => "this[]",
            { Method: { } method } when !inference.IsReadonly(method) => method.Name,
            _ => null,
        };
    }

    private static bool AllocatesReadonly(NewExpression allocation, PurityInference inference)
    {
        if(allocation.Constructor is { } constructor)
        {
            return constructor.Modifiers.IsReadonly || inference.IsReadonly(constructor);
        }

        if(PurityJudge.AllocatesTypeParameter(allocation))
        {
            return false;
        }

        return PurityJudge.ImplicitConstructorOf(allocation) is not { } type || inference.Of(type).Readonly;
    }

    private static void JudgeEntry(ObjectInitializerAssignment entry, Frame frame, AnalysisContext context, PurityInference inference)
    {
        if(ReadonlyInference.StoresUnowned(frame.Origins, entry, context.Model.Clones))
        {
            ReportStore(entry.Value, frame, context);
            return;
        }

        if(entry.Add is { } add)
        {
            if(!inference.IsReadonly(add) && !inference.Of(add).Local)
            {
                context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, entry.Node, [entry.Value], new NameValue(add.Name), new NameValue(frame.Describe()));
            }

            return;
        }

        if(entry.Member is PropertyResult { Property: { Setter: { } setter } property } && inference.Of(setter) is { Readonly: false, Local: false })
        {
            context.Report(ProgramAnalysisDiagnostics.ReadonlyContextSetsProperty, entry.Node, [entry.Value], new NameValue(property.Name), new NameValue(frame.Describe()));
        }
    }

    private static void JudgeGetter(
        Property property, Expression at, Frame frame, AnalysisContext context, PurityInference inference)
    {
        if(!inference.IsReadonlyGetter(property) && !frame.LocalOnOwn(property.Getter, property.Modifiers, at, inference))
        {
            context.Report(
                ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, at.Node, [at],
                new NameValue(property.Name), new NameValue(frame.Describe()));
        }
    }

    private static void JudgeLoop(ForEachStatement loop, Frame frame, AnalysisContext context, PurityInference inference)
    {
        var collection = loop.Collection;

        if(ClrCallbacks.IsUnrecorded(loop))
        {
            context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, collection.Node, [collection], new NameValue("GetEnumerator"), new NameValue(frame.Describe()));
            return;
        }

        foreach(var method in new[] { loop.GetEnumerator, loop.MoveNext, ClrCallbacks.DisposeOf(loop) })
        {
            if(method is not null && !inference.IsReadonly(method) && !frame.LocalOn(collection, method, inference))
            {
                context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, collection.Node, [collection], new NameValue(method.Name), new NameValue(frame.Describe()));
                return;
            }
        }

        if(loop.Current is { } current
            && !inference.IsReadonlyGetter(current)
            && !(frame.Origins.Of(collection) is Origin.Own && current.Getter is { } getter && inference.Of(getter).Local))
        {
            context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, collection.Node, [collection], new NameValue(current.Name), new NameValue(frame.Describe()));
        }
    }

    private static void ReportStore(Expression value, Frame frame, AnalysisContext context)
    {
        var origin = frame.Origins.Of(value) is Origin.Frozen ? "a frozen input" : "external";
        var named = value is LocalReferenceExpression local ? $"'{local.Local.Name}'" : "the value";

        context.Report(ProgramAnalysisDiagnostics.PureScopeStoresUnowned, value.Node, [value], new NameValue(named), new NameValue($"readonly {frame.Describe()}"), new NameValue(origin));
    }

    private static void JudgeExchange(IEnumerable<(Expression Target, Expression Value)> stores, Frame frame, AnalysisContext context, PurityInference inference)
    {
        var refused = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);

        foreach(var (target, value) in stores)
        {
            if(target is not MemberAccessExpression { Receiver: var receiver } || Written(target) is null || ReadonlyParameterReceivers.RootOf(receiver) is not { } parameter
                || refused.Add(parameter.Local))
            {
                JudgeAssignment(target, value, frame, context, inference);
            }
        }
    }

    private static void JudgeAssignment(
        Expression target, Expression value, Frame frame, AnalysisContext context, PurityInference inference)
    {
        if(target is ThisExpression)
        {
            if(frame.IsReadonly && frame.Member is not Constructor)
            {
                context.Report(ProgramAnalysisDiagnostics.ReadonlyContextWritesThroughRef, target.Node, [target], new NameValue("this"), new NameValue(frame.Describe()));
            }

            return;
        }

        if(target is MemberAccessExpression { Receiver: var fieldReceiver }
            && Written(target) is { } through
            && ReadonlyParameterReceivers.RootOf(fieldReceiver) is { } parameter)
        {
            context.Report(
                ProgramAnalysisDiagnostics.FieldAssignedOnReadonlyParameter, target.Node,
                [target], new NameValue(through.Name), new NameValue(ReadonlyParameterReceivers.Describe(fieldReceiver, parameter)));
            return;
        }

        if(target is MemberAccessExpression { Receiver: var setReceiver }
            && SetProperty(target) is { } setOnParameter
            && ReadonlyParameterReceivers.RootOf(setReceiver) is { Local.Parameter.Modifier.IsRef: false } setThrough
            && !ReadonlyInference.Declared(setOnParameter.Setter, setOnParameter.Modifiers).IsReadonly)
        {
            context.Report(
                ProgramAnalysisDiagnostics.ReadonlyParameterSetsProperty, target.Node,
                [target], new NameValue(setOnParameter.Name), new NameValue(ReadonlyParameterReceivers.Describe(setReceiver, setThrough)));
            return;
        }

        if(target is IndexExpression { Indexer: { } indexedOnParameter } setIndex
            && ReadonlyParameterReceivers.RootOf(setIndex.Receiver) is { Local.Parameter.Modifier.IsRef: false } indexThrough
            && !ReadonlyInference.Declared(indexedOnParameter.Setter, indexedOnParameter.Modifiers).IsReadonly)
        {
            context.Report(
                ProgramAnalysisDiagnostics.ReadonlyParameterSetsProperty, target.Node,
                [target], new NameValue("this[]"), new NameValue(ReadonlyParameterReceivers.Describe(setIndex.Receiver, indexThrough)));
            return;
        }

        var own = frame.Owns(target);

        if(frame.IsReadonly && ReadonlyInference.StoresUnowned(frame.Origins, target, value, context.Model.Clones))
        {
            ReportStore(value, frame, context);
            return;
        }

        if(target is InvocationExpression { Signature: { Modifiers.IsRef: true } referencing })
        {
            if(frame.IsReadonly && !own)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextWritesThroughRef, target.Node, [target],
                    new NameValue(referencing.Name), new NameValue(frame.Describe()));
            }

            return;
        }

        if(target is LocalReferenceExpression { Local: { IsRef: true } alias })
        {
            if(frame.IsReadonly && !own)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextWritesThroughRef, target.Node, [target],
                    new NameValue(alias.Name), new NameValue(frame.Describe()));
            }

            return;
        }

        if(ReadonlyInference.IndexedWriteTargetName(target) is { } reached)
        {
            if(frame.IsReadonly && !own)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextWritesThroughIndex, target.Node,
                    [target], new NameValue(reached), new NameValue(frame.Describe()));
            }

            return;
        }

        if(target is IndexExpression { Indexer: null } element)
        {
            if(frame.IsReadonly && !own)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextWritesThroughIndex, target.Node,
                    [target], new NameValue(element.Receiver is LocalReferenceExpression handed ? handed.Local.Name : "the value"), new NameValue(frame.Describe()));
            }

            return;
        }

        if(target is IndexExpression { Indexer: { } indexer })
        {
            if(ReadonlyInference.Declared(indexer.Setter, indexer.Modifiers).IsReadonly)
            {
                return;
            }

            if(frame.IsReadonly && !(own && LocalSetter(indexer.Setter, inference)))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextSetsProperty, target.Node,
                    [target], new NameValue("this[]"), new NameValue(frame.Describe()));
            }

            return;
        }

        if(SetProperty(target) is { } set)
        {
            if(frame.IsReadonly && !(own && LocalSetter(set.Setter, inference)) && !frame.MaySet(set, target, inference))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextSetsProperty, target.Node,
                    [target], new NameValue(set.Name), new NameValue(frame.Describe()));
            }

            return;
        }

        if(target is BackingFieldReferenceExpression)
        {
            if(frame.IsReadonly && !frame.BackingFieldExempt)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.FieldAssignedInReadonlyMember, target.Node,
                    [target], new NameValue("field"), new NameValue(frame.MemberName()));
            }

            return;
        }

        if(Written(target) is not { } field)
        {
            return;
        }

        if(frame.InReadonlyBlock && !own && (frame.IsReadonly || frame.SuspendedPrivilege(field)))
        {
            context.Report(
                ProgramAnalysisDiagnostics.FieldAssignedInReadonlyBlock, target.Node,
                [target], new NameValue(field.Name));
            return;
        }

        if(frame.Privileged && frame.Constructs(field, target))
        {
            return;
        }

        if(frame.IsReadonly && !own)
        {
            context.Report(
                ProgramAnalysisDiagnostics.FieldAssignedInReadonlyMember, target.Node,
                [target], new NameValue(field.Name), new NameValue(frame.MemberName()));
        }
        else if(field.Modifiers.IsReadonly && !frame.Constructs(field, target))
        {
            context.Report(
                ProgramAnalysisDiagnostics.ReadonlyFieldAssigned, target.Node,
                [target], new NameValue(field.Name), field.DeclaringType is { } declaring ? DiagnosticSnapshot.Type(declaring, declaring.Name) : new TypeValue("unavailable", "?"));
        }
    }

    private static Property? SetProperty(Expression target)
    {
        return target switch
        {
            PropertyReferenceExpression property => property.Property,
            MemberAccessExpression { Member: PropertyResult found } => found.Property,
            ExtensionPropertyAccessExpression extension => extension.Property,
            _ => null,
        };
    }

    private static bool LocalSetter(PropertyAccessor? setter, PurityInference inference)
    {
        return setter is not null && inference.Of(setter).Local;
    }

    private static Field? Written(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression field => field.Field,
            MemberAccessExpression { Member: FieldResult found } => found.Field,
            _ => null,
        };
    }
}