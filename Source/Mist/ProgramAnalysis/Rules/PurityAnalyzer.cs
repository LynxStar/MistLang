using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Defaultable-type initializers and default entries are pure scopes with no inputs (purity Requirement 12.1).
/// Judge them at the type alone to avoid repeating the refusal at constructors or allocations. A lambda
/// initializer remains a closure judged at conversion. Inferred promises are consulted only for callees
/// through <see cref="PurityInference"/>, never reported as declarations (Requirement 3).
/// </summary>
internal sealed class PurityAnalyzer : IProgramAnalyzer
{
    public string Id => "purity-checking";

    public void Analyze(AnalysisContext context)
    {
        new Walk(context).Run();
    }

    private sealed class Walk(AnalysisContext context)
    {
        private readonly PurityInference inference = context.Purity;
        private readonly Dictionary<(object Scope, ScopeKind Kind), Origins> origins = [];
        private readonly Dictionary<object, object> enclosingOf = new(ReferenceEqualityComparer.Instance);
        private readonly List<object> closures = [];
        private readonly List<(object Closure, ScopeDescription Scope, IReadOnlySet<object> Refused)> pureClosures = [];
        private readonly HashSet<object> reported = new(ReferenceEqualityComparer.Instance);

        public void Run()
        {
            inference.Prepare();

            foreach(var root in context.Bodies)
            {
                Collect(root.Root, root.Root);

                if(root.Root is LambdaExpression lambda)
                {
                    enclosingOf[lambda] = root;
                    closures.Add(lambda);
                }

                if(KindOf(root) is { } kind)
                {
                    JudgeRoot(root, kind);
                }
            }

            JudgeProjectedDeclarations();

            foreach(var closure in closures)
            {
                JudgeClosure(closure);
            }

            foreach(var (closure, scope, refused) in pureClosures)
            {
                Report(CapturedTupleWrites.Of(context.Graphs, closure, ScopesAround(closure)).Where(read => !refused.Contains(read) && reported.Add(read))
                    .Select(read => PurityJudge.CaptureChanges(read, scope)));
            }

            foreach(var reference in context.Nodes.OfType<FunctionReferenceExpression>())
            {
                if(reference.Type is IFunctionType { IsPure: true })
                {
                    JudgeReference(reference);
                }
            }

            foreach(var type in context.Types)
            {
                if(type is ConcreteType concrete && Defaultability.IsDefaultable(concrete))
                {
                    JudgeDefaults(concrete);
                }
                else if(type is ConcreteType { Modifiers.IsPure: true } promised && !promised.ConstructorsList.Exists(constructor => !constructor.Modifiers.IsStatic))
                {
                    JudgeImplicitConstructor(promised);
                }

                if(type is MemberType member)
                {
                    JudgeAutoSetters(member);
                }
            }
        }

        private void JudgeImplicitConstructor(ConcreteType type)
        {
            var scope = ScopeDescription.Of(ScopeKind.Pure, type);

            foreach(var initializer in PurityInference.ImplicitConstructorInitializers(type))
            {
                var origins = new Origins(context.Graphs, initializer, type, ScopeKind.Pure, keepsReceiver: inference.KeepsAllocation);
                Report(PurityJudge.Judge(initializer, ScopeKind.Pure, scope, origins, inference.Of, inference.RefusingCloneImplementation));
            }

            if(PurityJudge.JudgeChain(context.Graphs.Clones, type, ScopeKind.Pure, scope, inference.Of) is { } chain)
            {
                Report([chain]);
            }
        }

        private void JudgeAutoSetters(MemberType type)
        {
            foreach(var property in type.PropertiesList)
            {
                if(property is { Getter: { IsAuto: true } getter, Setter: { IsInit: false } written, DeclarationNode: { } read }
                    && KindOf(getter.OwnModifiers ?? property.Modifiers) is ScopeKind.Pure
                    && KindOf(written.OwnModifiers ?? property.Modifiers) is not (ScopeKind.Pure or ScopeKind.LocalReadonly))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.PureScopeReadsMutable, read, [],
                        new NameValue($"the storage of '{property.Name}'"), new NameValue(ScopeDescription.Of(ScopeKind.Pure, property).Text),
                        new NameValue("its setter can change it between reads, so an auto getter over it keeps local readonly at most"));
                }

                if(property is not { Setter: { IsAuto: true, IsInit: false } setter, DeclarationNode: { } at }
                    || KindOf(setter.OwnModifiers ?? property.Modifiers) is not ScopeKind.Pure and not ScopeKind.LocalReadonly)
                {
                    continue;
                }

                var kind = KindOf(setter.OwnModifiers ?? property.Modifiers)!.Value;

                context.Report(
                    ProgramAnalysisDiagnostics.PureScopeWrites, at, [],
                    new NameValue($"the storage of '{property.Name}'"), new NameValue(ScopeDescription.Of(kind, property).Text),
                    new NameValue($"an auto setter does nothing but write it, and a {ScopeDescription.Spell(kind)} setter writes nothing outside what it owns"));
            }
        }

        private void Collect(object node, object scope)
        {
            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                switch(child)
                {
                    case LambdaExpression lambda:
                        enclosingOf[lambda] = scope;
                        closures.Add(lambda);
                        Collect(lambda, lambda);
                        break;

                    case LocalFunctionStatement function:
                        enclosingOf[function] = scope;
                        closures.Add(function);
                        Collect(function, function);
                        break;

                    default:
                        Collect(child, scope);
                        break;
                }
            }
        }

        private void JudgeProjectedDeclarations()
        {
            foreach(var declaration in context.Bodies.Select(Written).OfType<WrittenPromise>()
                .Where(written => written is { Owner: ClassType { DisciplineSlot: not null, CloneSource: null }, Syntax: not null })
                .GroupBy(written => (written.Syntax, written.IsSetter)))
            {
                if(declaration.All(written => ProjectionLocality.IsProven(written.Owner)) && KindOf(declaration.First().Modifiers) is { } kind and not ScopeKind.Pure)
                {
                    JudgeProjectedDeclaration([.. declaration], kind);
                }
            }
        }

        // Element cleanup or element storage can break the promise on some projections. An operation refused on all of them breaks the declaration itself.
        private void JudgeProjectedDeclaration(IReadOnlyList<WrittenPromise> projections, ScopeKind kind)
        {
            var refused = projections.Select(projection => PurityJudge.Judge(
                projection.Root.Root, kind, ScopeDescription.Of(kind, projection.Root.Member), OriginsFor(projection.Root.Root, kind),
                member => inference.AsWritten(member, projection.Owner!), inference.RefusingCloneImplementation).ToList()).ToList();

            Report(refused[0].Where(finding => refused.TrueForAll(others => others.Exists(other => ReferenceEquals(other.At, finding.At)))));
        }

        private static ScopeKind? KindOf(SourceRoot root)
        {
            return Written(root) is { } written ? KindOf(ProjectionLocality.Declared(written.Modifiers, written.Owner)) : null;
        }

        private static WrittenPromise? Written(SourceRoot root)
        {
            return root.Member switch
            {
                Method method => new WrittenPromise(root, method.Modifiers, method.DeclaringType, method.DeclarationNode, IsSetter: false),
                Property property when PurityInference.AccessorOf(property.Getter, property.Setter, root.Root) is { } accessor =>
                    new WrittenPromise(root, accessor.OwnModifiers ?? property.Modifiers, property.DeclaringType, property.DeclarationNode, ReferenceEquals(accessor, property.Setter)),
                Indexer indexer when PurityInference.AccessorOf(indexer.Getter, indexer.Setter, root.Root) is { } accessor =>
                    new WrittenPromise(root, accessor.OwnModifiers ?? indexer.Modifiers, indexer.DeclaringType, indexer.DeclarationNode, ReferenceEquals(accessor, indexer.Setter)),
                _ => null,
            };
        }

        private sealed record WrittenPromise(SourceRoot Root, MemberModifiers Modifiers, MemberType? Owner, SyntaxNode? Syntax, bool IsSetter);

        private static ScopeKind? KindOf(MemberModifiers modifiers)
        {
            return modifiers switch
            {
                { IsIntrinsic: true } => null,
                { IsPure: true } => ScopeKind.Pure,
                { IsLocal: true, IsReadonly: true } => ScopeKind.LocalReadonly,
                { IsLocal: true } => ScopeKind.Local,
                _ => null,
            };
        }

        private void JudgeRoot(SourceRoot root, ScopeKind kind)
        {
            var scope = ScopeDescription.Of(kind, root.Member);
            Report(PurityJudge.Judge(root.Root, kind, scope, OriginsFor(root.Root, kind), inference.Of, inference.RefusingCloneImplementation));

            if(root.Member is not Constructor constructor || !ReferenceEquals(constructor.Body, root.Root))
            {
                return;
            }

            if(constructor.DeclaringType is ConcreteType type && !Defaultability.IsDefaultable(type))
            {
                foreach(var initializer in PurityInference.InstanceInitializers(constructor))
                {
                    var origins = new Origins(context.Graphs, initializer, constructor, kind, keepsReceiver: inference.KeepsAllocation);
                    Report(PurityJudge.Judge(initializer, kind, scope, origins, inference.Of, inference.RefusingCloneImplementation));
                }
            }

            if(PurityJudge.JudgeChain(context.Graphs.Clones, constructor, kind, scope, inference.Of) is { } chain)
            {
                Report([chain]);
            }
        }

        private void JudgeClosure(object closure)
        {
            switch(closure)
            {
                case LambdaExpression lambda when LambdaKind(lambda) is { } kind:
                    ReportClosure(lambda, kind, ScopeDescription.Lambda(kind));
                    break;

                case LocalFunctionStatement function when KindOf(function.Function.Modifiers) is { } kind:
                    ReportClosure(function, kind, ScopeDescription.LocalFunction(kind, function.Function.Name));
                    break;
            }
        }

        private void ReportClosure(object closure, ScopeKind kind, ScopeDescription scope)
        {
            var findings = PurityJudge.Judge(closure, kind, scope, OriginsFor(closure, kind), inference.Of, inference.RefusingCloneImplementation).ToList();
            Report(findings);

            if(kind is ScopeKind.Pure)
            {
                var about = findings.SelectMany(finding => finding.About).ToList();
                reported.UnionWith(about);
                pureClosures.Add((closure, scope, about.SelectMany(BodyWalker.DescendantsAndSelf).ToHashSet(ReferenceEqualityComparer.Instance)));
            }
        }

        private List<object> ScopesAt(Expression expression)
        {
            var closure = closures.FindLast(closure => BodyWalker.DescendantsAndSelf(closure).Contains(expression));
            return closure is null ? context.RootOf(expression) is { } root ? [root] : [] : [closure, .. ScopesAround(closure)];
        }

        private List<object> ScopesAround(object closure)
        {
            var scopes = new List<object>();
            for(var outer = enclosingOf.GetValueOrDefault(closure); outer is not null; outer = enclosingOf.GetValueOrDefault(outer))
            {
                scopes.Add(outer is SourceRoot source ? source.Root : outer);
            }

            return scopes;
        }

        private static ScopeKind? LambdaKind(LambdaExpression lambda)
        {
            if(lambda.IsPure || lambda.Type is IFunctionType { IsPure: true })
            {
                return ScopeKind.Pure;
            }

            return lambda.IsLocal ? ScopeKind.Local : null;
        }

        private void JudgeReference(FunctionReferenceExpression reference)
        {
            var promise = inference.Of(reference.Method);

            if(!promise.Pure)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.PureFunctionRequired, reference.Node, [reference],
                    new NameValue(reference.Method.Name), DiagnosticSnapshot.Type(reference.Type), new NameValue(promise.Display));
            }
            else if(reference.Receiver is { } receiver && Origins.ReceiverLevel(context.Graphs, reference.Method) == ThisTier.Frozen
                && (reference.Method.DeclaredThisTier is not null || promise.RequiresFrozenReceiver) && !Origins.IsUnchangeable(receiver.Type)
                && OwnedTypes.IsOwnedType(receiver.Type, context.Model.Clones))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.PureFunctionRequired, reference.Node, [reference],
                    new NameValue(reference.Method.Name), DiagnosticSnapshot.Type(reference.Type), new NameValue("pure only while its receiver is frozen, a loan the function value outlives"));
            }
            else if(reference.Method.ParametersList.Find(parameter => parameter.Modifier.Ownership is OwnershipKind.Frozen or OwnershipKind.Owned) is { } lent)
            {
                var tier = lent.Modifier.Ownership == OwnershipKind.Frozen ? "lent frozen" : "moved in";

                context.Report(
                    ProgramAnalysisDiagnostics.PureFunctionRequired, reference.Node, [reference],
                    new NameValue(reference.Method.Name), DiagnosticSnapshot.Type(reference.Type),
                    new NameValue($"pure only while its argument for '{lent.Name}' is {tier}, which a call through the function value never does"));
            }
            else if(reference.Method.ContextBindingsList is [var ambient, ..])
            {
                context.Report(
                    ProgramAnalysisDiagnostics.PureFunctionRequired, reference.Node, [reference],
                    new NameValue(reference.Method.Name), DiagnosticSnapshot.Type(reference.Type),
                    new NameValue($"pure only given the ambient '{TypeDisplay.Mist(ambient.ContextType)}' it reads, an input a call through the function value does not supply"));
            }
            else if(reference.Method is { Modifiers.IsStatic: true, DeclaringType: ConcreteType declaring }
                && context.Graphs.InitializerOf(declaring) is { IsPrecise: true } initializer && !inference.Of(initializer).Pure)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.PureFunctionRequired, reference.Node, [reference],
                    new NameValue(reference.Method.Name), DiagnosticSnapshot.Type(reference.Type),
                    new NameValue($"pure only once the static initializers of '{declaring.Name}' have run, and a call through the function value can be the first use of the type"));
            }
            else if(!reference.Method.Modifiers.IsPure && LocalFunctionReads.Entered(reference) is not null
                && CapturedTupleWrites.Of(context.Graphs, reference, ScopesAt(reference)).FirstOrDefault() is { Local: var captured })
            {
                context.Report(
                    ProgramAnalysisDiagnostics.PureFunctionRequired, reference.Node, [reference],
                    new NameValue(reference.Method.Name), DiagnosticSnapshot.Type(reference.Type),
                    new NameValue($"pure only until captured variable '{captured.Name}' is written, which can happen after this conversion"));
            }
        }

        private void JudgeDefaults(ConcreteType type)
        {
            foreach(var slot in InstanceStorage.Of(type))
            {
                if(slot.Initializer is { } initializer)
                {
                    JudgeDefault(initializer, slot.Member, ScopeDescription.FieldInitializer(slot.Name, type.Name), type);
                }
            }

            foreach(var entry in type.DefaultBlock?.Entries ?? [])
            {
                JudgeEntry(entry, type.Name, type);
            }
        }

        private void JudgeEntry(DefaultEntry entry, string boundTypeName, ConcreteType type)
        {
            switch(entry)
            {
                case DefaultValueEntry valued:
                    JudgeDefault(valued.Value, member: null, ScopeDescription.DefaultEntry(entry.FieldName, boundTypeName), type);
                    break;

                case DefaultBindingEntry binding:
                    var nestedName = binding.BoundType is { } bound ? TypeDisplay.Mist(bound) : boundTypeName;

                    foreach(var nested in binding.NestedEntries)
                    {
                        JudgeEntry(nested, nestedName, type);
                    }

                    break;
            }
        }

        private void JudgeDefault(Expression root, object? member, ScopeDescription scope, ConcreteType type)
        {
            var noInputs = new Origins(context.Graphs, root, member, ScopeKind.Pure, keepsReceiver: inference.KeepsAllocation);

            var findings = PurityJudge.Judge(root, ScopeKind.Pure, scope, noInputs, inference.Of, inference.RefusingCloneImplementation)
                .DistinctBy(finding => (finding.At, finding.Descriptor.Number, DiagnosticRenderer.Render(finding.Descriptor, [.. finding.Args])));

            foreach(var finding in findings)
            {
                context.ReportWrapped(
                    ProgramAnalysisDiagnostics.DefaultNotConsistent, finding,
                    new NameValue(char.ToUpperInvariant(scope.Text[0]) + scope.Text[1..]), DiagnosticSnapshot.Type(type, type.Name));
            }
        }

        private Origins OriginsFor(object scope, ScopeKind kind)
        {
            if(origins.TryGetValue((scope, kind), out var known))
            {
                return known;
            }

            var made = scope switch
            {
                LambdaExpression lambda => new Origins(context.Graphs, lambda, lambda, kind, OriginsFor(enclosingOf[lambda], kind), capturesAreInputs: kind is ScopeKind.Pure),
                LocalFunctionStatement function => new Origins(context.Graphs, function, function.Function, kind, OriginsFor(enclosingOf[function], kind), capturesAreInputs: kind is ScopeKind.Pure),
                SourceRoot source => new Origins(context.Graphs, source.Root, source.Member, kind, keepsReceiver: inference.KeepsAllocation),
                _ => new Origins(context.Graphs, scope, context.MemberOf(scope), kind, keepsReceiver: inference.KeepsAllocation),
            };

            origins[(scope, kind)] = made;
            return made;
        }

        private void Report(IEnumerable<Finding> findings)
        {
            foreach(var finding in findings)
            {
                context.Report(finding.Descriptor, finding.At, finding.About, finding.Args);
            }
        }
    }
}