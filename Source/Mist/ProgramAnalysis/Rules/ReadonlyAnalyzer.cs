using Mist.ProgramAnalysis.Content;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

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
        var inference = context.Purity;
        inference.Prepare();
        var promises = new FormatPromises();

        foreach(var root in context.Bodies.Where(root => !SourceBodies.IsTrusted(root.Member)))
        {
            var frame = Frame.For(context.Graphs, root, inference);
            Walk(root.Root, frame, context, inference, promises);

            if(frame.IsReadonly && !ReferenceEquals(PurityJudge.NestedExitScope(root.Root), root.Root))
            {
                JudgeExits(root.Root, root.Member, frame, context, inference);
            }
        }

        JudgeClosings(context, inference, promises);
        JudgeHandling(context, inference);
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

        if(frame.IsReadonly && PurityJudge.NestedExitScope(node) is { } nested)
        {
            JudgeExits(nested, frame.Member, frame, context, inference);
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
        foreach(var exit in PurityJudge.ExitDropEffects(context.Graphs, root, member).DistinctBy(exit => (exit.At, exit.Drop)))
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
        if(node is InvocationExpression { Method: { } method } && TaskResult.IsDrop(method))
        {
            return;
        }

        promises.Observe(node);

        if(frame.IsReadonly)
        {
            JudgeTriggers(node, frame, context, inference, promises);
        }
        else if(node is Expression formatted)
        {
            JudgeFormatting(formatted, frame, context, inference, promises);
        }

        if(ReadonlyLocalReceivers.MutableImplicitCall(context.Graphs,
            node, scrutinee, inference.IsReadonly, inference.IsReadonlyGetter, inference.IsReadonlyGetter, !frame.IsReadonly, context.Model.Clones) is { } implicitCall)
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

        if(!frame.IsReadonly)
        {
            foreach(var (site, call) in ReadonlyLocalReceivers.MutableConstrainedReads(context.Graphs, node, inference.IsReadonly, inference.IsReadonlyGetter, inference.IsReadonlyGetter))
            {
                context.Report(call.Diagnostic, site, [], new NameValue(call.Member), new NameValue(call.Receiver));
            }
        }

        if(node is NewExpression creation)
        {
            foreach(var entry in creation.Initializer)
            {
                if(entry is { IsTargetFailed: false, Member: FieldResult { Field: { Modifiers.IsReadonly: false } inherited } } && ReadonlyStorage.InheritsReadonly(creation.Type, inherited.DeclaringType))
                {
                    ReportFixed(context, inherited, entry.Node);
                }
            }
        }

        var memberCall = node is Expression callSite && callSite is InvocationExpression or IndexExpression { Slice.Method: not null }
            ? ReadonlyLocalReceivers.MutableCall(context.Graphs, callSite, inference.IsReadonly, !frame.IsReadonly, context.Model.Clones)
            : null;
        var getterCall = node is Expression getterSite && getterSite is MemberAccessExpression { Member: PropertyResult } or ExtensionPropertyAccessExpression or IndexExpression
            ? ReadonlyLocalReceivers.MutableGetter(context.Graphs,
                getterSite, context.DirectionOf(getterSite), inference.IsReadonlyGetter, inference.IsReadonlyGetter, !frame.IsReadonly, context.Model.Clones)
            : null;
        JudgeCounted(node, frame, context, inference, getterCall?.Member, memberCall is not null);

        switch(node)
        {
            case AssignmentExpression assignment when Exchanges.TakeOf(assignment) is { } take:
                JudgeExchange([(assignment.Target, assignment.Value), .. Exchanges.Stores(take)], frame, context, inference);
                break;

            case AssignmentExpression assignment:
                foreach(var (target, value) in Deconstructions.Stores(assignment))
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

            case ObjectInitializerAssignment { IsTargetFailed: false, Member: FieldResult { Field: { Modifiers.IsReadonly: true } initialized } } entry:
                ReportFixed(context, initialized, entry.Node);
                break;

            case ObjectInitializerAssignment { IsTargetFailed: false } entry when frame.IsReadonly:
                JudgeEntry(entry, frame, context, inference);
                break;

            case Expression expression when memberCall is not null || getterCall is not null:
                if(memberCall is { } namedCall)
                {
                    context.Report(namedCall.Diagnostic, expression.Node, [expression], new NameValue(namedCall.Member), new NameValue(namedCall.Receiver));
                }

                if(getterCall is { } namedGetter)
                {
                    context.Report(namedGetter.Diagnostic, expression.Node, [expression], new NameValue(namedGetter.Member), new NameValue(namedGetter.Receiver));
                }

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

            case CloneExpression clone when frame.IsReadonly:
                if(CloneWrites(clone, frame, context, inference))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, clone.Node, [clone],
                        new NameValue("Clone"), new NameValue(frame.Describe()));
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

            case PropertySubpattern subpattern when frame.IsReadonly && PatternCalls.GetterOf(subpattern) is { } tested:
                if(!inference.IsReadonlyGetter(tested))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, subpattern.Node, [],
                        new NameValue(tested.Name), new NameValue(frame.Describe()));
                }

                break;
        }
    }

    private static bool CloneWrites(CloneExpression clone, Frame frame, AnalysisContext context, PurityInference inference)
    {
        bool writes(Method method)
        {
            return !inference.IsReadonly(method) && !frame.LocalOn(clone.Source, method, inference);
        }

        return clone.CopiesOwnedFields
            ? CloneCalls.ForOwnedFields(context.Graphs, clone, context.Model.Clones).Any(call => call.Method is not { } fieldClone || writes(fieldClone))
            : PurityJudge.CloneOf(clone.Type) is { } method && writes(method);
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
                && context.Graphs.InitializerOf(trigger.Type) is var initializer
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

    private static void JudgeCounted(
        object node, Frame frame, AnalysisContext context, PurityInference inference, string? namedGetter, bool hasNamedSliceCall)
    {
        if(!frame.IsReadonly)
        {
            return;
        }

        if(node is IndexExpression { } index && (index.FromEnd?.Count ?? index.Slice?.Count) is { } count && namedGetter != count.Name)
        {
            JudgeGetter(count, index, frame, context, inference);
        }

        if(!hasNamedSliceCall && node is IndexExpression { Slice.Method: { } method } sliced
            && !inference.IsReadonly(method) && !frame.LocalOn(sliced.Receiver, method, inference))
        {
            context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, sliced.Node, [sliced], new NameValue(method.Name), new NameValue(frame.Describe()));
        }

        if(node is ListPattern list && MutableRead(list, inference) is { } mutable)
        {
            context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, list.Node, [], new NameValue(mutable), new NameValue(frame.Describe()));
        }
    }

    private static string? MutableRead(ListPattern list, PurityInference inference)
    {
        return PatternCalls.Of(list).Select(accessor => accessor switch
        {
            Property count when !inference.IsReadonlyGetter(count) => count.Name,
            Indexer indexer when !inference.IsReadonlyGetter(indexer) => "this[]",
            Method method when !inference.IsReadonly(method) => method.Name,
            _ => null,
        }).FirstOrDefault(name => name is not null);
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
        if(property.Getter is { } getter && !inference.IsReadonlyGetter(property) && !frame.LocalOnOwn(getter, property.Modifiers, at, inference))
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

        foreach(var method in LoopEnumerators.CallsReachingPastTheEnumerator(loop))
        {
            if(!inference.IsReadonly(method) && !frame.LocalOn(collection, method, inference))
            {
                context.Report(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, collection.Node, [collection], new NameValue(method.Name), new NameValue(frame.Describe()));
                return;
            }
        }

        if(LoopEnumerators.CurrentReachingPastTheEnumerator(loop) is { } current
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
        var refused = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var (target, value) in stores)
        {
            if(ReadonlyParameterReceivers.WriteThrough(context.Graphs, target, context.Model.Clones) is not { } write
                || write.Diagnostic != ProgramAnalysisDiagnostics.FieldAssignedOnReadonlyParameter || refused.Add(write.Root))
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

        if(ReadonlyParameterReceivers.WriteThrough(context.Graphs, target, context.Model.Clones) is { } write)
        {
            write.Report(context, target);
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

        if(StorageLocations.ReturnedReference(target) is { } returned)
        {
            if(frame.IsReadonly && frame.Origins.OfReferent(target) is not Origin.Own)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyContextWritesThroughRef, target.Node, [target],
                    new NameValue(returned), new NameValue(frame.Describe()));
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

        if(target is IndexExpression index)
        {
            if(frame.IsReadonly)
            {
                JudgeIndexedAssignment(index, own, frame, context, inference);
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
            else if(frame.SetsOutsideConstruction(set, target))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyPropertySet, target.Node,
                    [target], new NameValue(set.Name), set.DeclaringType is { } declaring ? DiagnosticSnapshot.Type(declaring, declaring.Name) : new TypeValue("unavailable", "?"));
            }

            return;
        }

        if(target is BackingFieldReferenceExpression)
        {
            if(frame.IsReadonly && !frame.BackingFieldExempt)
            {
                if(frame.InReadonlyBlock)
                {
                    context.Report(ProgramAnalysisDiagnostics.FieldAssignedInReadonlyBlock, target.Node, [target], new NameValue("field"));
                }
                else
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.FieldAssignedInReadonlyMember, target.Node,
                        [target], new NameValue("field"), new NameValue(frame.MemberName()));
                }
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
        else if(frame.IsFixed(field, target))
        {
            ReportFixed(context, field, target.Node, target);
        }
    }

    private static void ReportFixed(AnalysisContext context, Field field, SyntaxNode at, params Expression[] about)
    {
        context.Report(
            ProgramAnalysisDiagnostics.ReadonlyFieldAssigned, at, about,
            new NameValue(field.Name), field.DeclaringType is { } declaring ? DiagnosticSnapshot.Type(declaring, declaring.Name) : new TypeValue("unavailable", "?"));
    }

    private static void JudgeIndexedAssignment(IndexExpression index, bool own, Frame frame, AnalysisContext context, PurityInference inference)
    {
        if(own && (index.Indexer is null || LocalSetter(index.Indexer.Setter, inference)))
        {
            return;
        }

        var reached = own ? null : ReadonlyInference.IndexedWriteTargetName(index);
        if(index.Indexer is not null && reached is null)
        {
            context.Report(ProgramAnalysisDiagnostics.ReadonlyContextSetsProperty, index.Node,
                [index], new NameValue("this[]"), new NameValue(frame.Describe()));
            return;
        }

        reached ??= index.Receiver is LocalReferenceExpression handed ? handed.Local.Name : "the value";
        context.Report(ProgramAnalysisDiagnostics.ReadonlyContextWritesThroughIndex, index.Node,
            [index], new NameValue(reached), new NameValue(frame.Describe()));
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