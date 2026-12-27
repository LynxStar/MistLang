using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed class RefLocalScopes
{
    public static RefLocalScopes Empty { get; } = new(compounds: null);

    private const int MethodScope = 1;

    private readonly Dictionary<LocalVariable, int> declarations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> initializers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<StackallocExpression, int> allocations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, int> evaluations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, int> held = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> scoped = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, RefLocalScopes> views = [];
    private readonly RefLocalScopes? receiverBound;
    private readonly int getterRead;
    private readonly bool forStores;
    private readonly CompoundAssignments? compounds;
    private RefLocalScopes? byRefIndexes;
    private HashSet<Expression> lentReads = [];
    private HashSet<Expression>? storedSlots;

    private RefLocalScopes(CompoundAssignments? compounds, bool forStores = false)
    {
        this.compounds = compounds;
        this.forStores = forStores;
    }

    private RefLocalScopes(RefLocalScopes receiverBound)
    {
        this.receiverBound = receiverBound;
        compounds = receiverBound.compounds;
        declarations = receiverBound.declarations;
        initializers = receiverBound.initializers;
        allocations = receiverBound.allocations;
        evaluations = receiverBound.evaluations;
    }

    private RefLocalScopes(RefLocalScopes outer, int getterRead, Dictionary<StackallocExpression, int> allocations)
    {
        receiverBound = outer.receiverBound;
        compounds = outer.compounds;
        declarations = outer.declarations;
        initializers = outer.initializers;
        evaluations = outer.evaluations;
        scoped = outer.scoped;
        this.allocations = allocations;
        this.getterRead = getterRead;
    }

    public static RefLocalScopes Of(object root, CompoundAssignments? compounds = null)
    {
        var rebinds = BodyWalker.DescendantsAndSelf(root).OfType<RefRebindStatement>().Where(node => node.Local is not null).ToList();
        if(rebinds.Count == 0)
        {
            return Empty;
        }

        var scopes = new RefLocalScopes(compounds ?? new CompoundAssignments());
        scopes.Read(root);
        scopes.Settle(rebinds);
        var settled = new RefLocalScopes(scopes);
        settled.Settle(rebinds);
        settled.lentReads = BodyWalker.DescendantsAndSelf(root).OfType<IndexExpression>().Where(LendsGetterRead)
            .Select(index => Operands.Unwrapped(index.Index)).ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
        return settled;
    }

    /// <summary>
    /// The scopes C# compares when a ref struct is stored in a local of <paramref name="body"/>. Stack memory lasts
    /// until the method returns there, where a rebound ref local is held to the block that allocates it.
    /// </summary>
    public static RefLocalScopes OfStores(object body, CompoundAssignments compounds)
    {
        var scopes = new RefLocalScopes(compounds, forStores: true);
        scopes.Read(body);
        return scopes;
    }

    /// <summary>
    /// The class slot reads that a stored ref struct of <paramref name="root"/> outlives the block of. The analysis
    /// lets them last as long as the object does, so the backend has to write each one as storage that does.
    /// </summary>
    public static IReadOnlySet<Expression> StoredSlots(object root, CompoundAssignments compounds)
    {
        var slots = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var scopes = new RefLocalScopes(compounds, forStores: true) { storedSlots = slots };
        scopes.Read(root);
        var outlives = false;
        foreach(var (target, value) in BodyWalker.DescendantsAndSelf(root).SelectMany(scopes.Stores))
        {
            outlives |= scopes.OutlivesValue(target, value);
        }

        return outlives ? slots : new HashSet<Expression>();
    }

    private IEnumerable<(Expression Target, Expression Value)> Stores(object node)
    {
        return node switch
        {
            AssignmentExpression { IsCoalescing: false } assignment => [(assignment.Target, assignment.Value)],
            CompoundAssignmentExpression compound => Stores(compounds!.LongForm(compound)),
            _ => Exchanges.Stores(node),
        };
    }

    public bool LendsRead(Expression read)
    {
        return lentReads.Contains(read);
    }

    public bool OutlivesValue(Expression target, Expression value)
    {
        return ValueDepth(value) > ValueDepth(target);
    }

    public bool RequiresScoped(LocalVariable local)
    {
        return scoped.Contains(local);
    }

    public bool OutlivesSource(RefRebindStatement rebind)
    {
        return rebind.Local is { } local && declarations.TryGetValue(local, out var depth) && SourceDepth(rebind.Source) > depth;
    }

    public static RefRebindStatement? EscapingRebind(object root, FlowGraphs graphs)
    {
        var scopes = Of(root, graphs.Compounds);
        if(scopes == Empty)
        {
            return null;
        }

        var content = new FlowContent(graphs.Clones, graphs.GraphOf(root));
        return BodyWalker.DescendantsAndSelf(root).OfType<RefRebindStatement>().FirstOrDefault(rebind =>
            scopes.OutlivesSource(rebind) || (rebind.Source is InvocationExpression call
                && content.Of(call).Runs.Any(run => run.Inputs.Any(input => scopes.OutlivesInput(rebind, input)))));
    }

    public bool OutlivesInput(RefRebindStatement rebind, BoundInput input)
    {
        return rebind.Local is { } local && declarations.TryGetValue(local, out var depth)
            && input is { Source: { } source, Formal: { } formal } && LentDepth(source, formal.Modifier) > depth;
    }

    private void Settle(List<RefRebindStatement> rebinds)
    {
        // An unscoped C# ref takes its escape scope from its initializer. A scoped ref uses its declaration scope.
        var previous = -1;
        while(previous != scoped.Count)
        {
            previous = scoped.Count;
            foreach(var rebind in rebinds)
            {
                var local = rebind.Local!;
                if(initializers.TryGetValue(local, out var initializer) && !OutlivesSource(rebind)
                    && SourceDepth(rebind.Source) > SourceDepth(initializer))
                {
                    _ = scoped.Add(local);
                    held.Clear();
                    views.Clear();
                }
            }
        }
    }

    private int SourceDepth(Expression source)
    {
        if(receiverBound is null)
        {
            return Depth(source, MethodScope);
        }

        var read = receiverBound.Depth(source, MethodScope);
        if(!views.TryGetValue(read, out var view))
        {
            views[read] = view = new RefLocalScopes(this, read, allocations);
        }

        return view.Depth(source, MethodScope);
    }

    private void Read(object root)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        var scrutinees = FrameLifetimes.ScrutineesIn(nodes);
        var ahead = nodes.OfType<ForEachStatement>().Select(loop => loop.Collection).Where(collection => !Binds(collection)).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var (node, (depth, stackallocDepth)) in BodyWalker.DescendantsAndSelf(root, (Depth: 0, StackallocDepth: 0), (node, scope) => node switch
        {
            Block or ForStatement or ForEachStatement or WithBlockStatement or IfStatement { ConditionBinds: true } or WhileStatement => (scope.Depth + 1, scope.Depth + 1),
            SwitchArm => (scope.Depth + 1, scope.StackallocDepth),
            _ when ahead.Contains(node) => (scope.Depth - 1, scope.Depth - 1),
            _ => scope,
        }))
        {
            if(node is Expression evaluated)
            {
                evaluations[evaluated] = depth;
            }

            switch(node)
            {
                case LocalDeclarationStatement declaration:
                    Declare(declaration.Local, depth, declaration.Initializer);
                    break;

                case StackallocExpression allocation:
                    allocations[allocation] = forStores ? MethodScope : stackallocDepth;
                    break;

                case TupleDeconstructionStatement deconstruction:
                    foreach(var local in deconstruction.Targets)
                    {
                        Declare(local, depth, deconstruction.Initializer);
                    }

                    break;

                case ForEachStatement loop:
                    Declare(loop.Variable, depth, loop.Collection);
                    break;

                case WithBlockStatement { Binding: { } local } with:
                    Declare(local, depth, with.Value);
                    break;

                case Pattern { Binding: { } local } pattern:
                    Declare(local, depth, scrutinees.GetValueOrDefault(pattern));
                    break;
            }
        }
    }

    private static bool Binds(object node)
    {
        return node is Pattern { Binding: not null }
            || (node is not (SwitchArm or LambdaExpression or AsyncBlockExpression) && BodyWalker.ChildrenOf(node).Any(Binds));
    }

    private void Declare(LocalVariable local, int depth, Expression? source)
    {
        declarations[local] = depth;
        if(source is not null && (local.IsRef || RefStructs.Is(local.Type)))
        {
            initializers[local] = source;
        }
    }

    /// <summary>
    /// C# scopes a struct's <c>this</c> to the method, so only a reference to the receiver's own storage passes
    /// <paramref name="receiver"/> as <see cref="MethodScope"/>. What a ref-returning member or a span held by the
    /// receiver refers to may outlive the call and keeps the caller's scope.
    /// </summary>
    private int Depth(Expression expression, int receiver = 0)
    {
        return expression switch
        {
            LocalReferenceExpression { Local.Parameter.Modifier.IsRef: true } => 0,
            LocalReferenceExpression { Local: var local } when local.IsRef && !RequiresScoped(local)
                => initializers.TryGetValue(local, out var initializer) ? Depth(initializer, receiver) : 0,
            LocalReferenceExpression { Local: var local } => declarations.GetValueOrDefault(local, MethodScope),
            ThisExpression self when OwnedTypes.IsValue(self.Type) => receiver,
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false, DeclaringType: { } owner } } when OwnedTypes.IsValue(owner) => receiver,
            BackingFieldReferenceExpression { Property: { Modifiers.IsStatic: false, DeclaringType: { } owner } } when OwnedTypes.IsValue(owner) => receiver,
            MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsStatic: false } } access when RefStructs.Is(access.Receiver.Type)
                => ValueDepth(access.Receiver),
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } } access
                when OwnedTypes.IsValueHolder(access.Receiver.Type) => Depth(access.Receiver, receiver),
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false } property } } access
                when OwnedTypes.IsValueHolder(access.Receiver.Type) && !LendsOtherStorage(property, property.Modifiers) => Depth(access.Receiver),
            IndexExpression index when RefStructs.Is(index.Receiver.Type) => IndexedDepth(index),
            IndexExpression { Indexer: { Modifiers.IsRef: true } indexer } index
                => OwnedTypes.IsValueHolder(index.Receiver.Type) && !LendsOtherStorage(indexer, indexer.Modifiers)
                    ? Depth(index.Receiver) : ByRefIndexDepth(index),
            InvocationExpression { Signature.Modifiers.IsRef: true } call => CallDepth(call),
            ImplicitConversionExpression { Operator: null } converted => Depth(converted.Operand, receiver),
            _ => 0,
        };
    }

    // C# fixes a ref struct's scope where it is introduced, so a local holding one is read through what introduced it.
    // Judging it by its own block instead would refuse storage that outlives the block.
    private int ValueDepth(Expression expression)
    {
        return expression switch
        {
            _ when !RefStructs.Is(expression.Type) => 0,
            StackallocExpression allocation => allocations.GetValueOrDefault(allocation, 1),
            LocalReferenceExpression { Local: var local } => HeldDepth(local),
            NewExpression creation => Math.Max(
                LentDepth(creation.Arguments, creation.Constructor?.ParametersList),
                creation.Initializer.Select(entry => ValueDepth(entry.Value)).DefaultIfEmpty().Max()),
            InvocationExpression call => CallDepth(call),
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers.IsStatic: false } } access
                => ValueDepth(access.Receiver),
            ExtensionPropertyAccessExpression extension => ValueDepth(extension.Receiver),
            IndexExpression index => IndexedDepth(index),
            BinaryExpression binary => LentDepth([binary.Left, binary.Right], binary.Operator?.ParametersList),
            UnaryExpression unary => LentDepth([unary.Operand], unary.Operator?.ParametersList),
            ImplicitConversionExpression conversion => ValueDepth(conversion.Operand),
            CastExpression cast => ValueDepth(cast.Operand),
            AsExpression converted => ValueDepth(converted.Operand),
            AssignmentExpression { IsCoalescing: false } assignment => ValueDepth(assignment.Value),
            CompoundAssignmentExpression compound => ValueDepth(compounds?.LongForm(compound) ?? CompoundAssignments.Expand(compound)),
            ReplaceExpression replace => ValueDepth(replace.Slot),
            SwitchExpression switched => Math.Min(
                switched.Arms.Select(arm => ValueDepth(arm.Result)).DefaultIfEmpty().Max(), evaluations.GetValueOrDefault(switched)),
            _ => 0,
        };
    }

    private int HeldDepth(LocalVariable local)
    {
        if(!held.TryGetValue(local, out var depth) && initializers.TryGetValue(local, out var initializer))
        {
            held[local] = depth = ValueDepth(initializer);
        }

        return depth;
    }

    // C# lets what a getter returned outlive the block where a ref local is rebound, though not where a ref struct is stored.
    private static bool LendsGetterRead(IndexExpression index)
    {
        return index is { Indexer.ParametersList: [{ Modifier.Direction: ByRefDirection.Ref or ByRefDirection.In }], ParameterType: { } type }
            && ReferenceReceivers.IsGetterRead(index.Index, type);
    }

    private static Expression? LentSlot(IndexExpression index)
    {
        return LendsGetterRead(index) ? ReferenceReceivers.ClassSlot(index.Index, index.ParameterType!) : null;
    }

    private int SlotDepth(Expression argument, Expression slot)
    {
        return storedSlots?.Add(slot) is null ? 0 : evaluations.GetValueOrDefault(argument);
    }

    private int GetterDepth(Expression read)
    {
        return Operands.Unwrapped(read) switch
        {
            MemberAccessExpression access => ValueDepth(access.Receiver),
            IndexExpression index => IndexedDepth(index),
            _ => 0,
        };
    }

    private int IndexedDepth(IndexExpression index)
    {
        return Math.Max(ValueDepth(index.Receiver), IndexDepth(index));
    }

    /// <summary>
    /// Asks with no <see cref="allocations"/>, because C# gives a <c>stackalloc</c> the method's scope in any block.
    /// </summary>
    private int ByRefIndexDepth(IndexExpression index)
    {
        if(receiverBound is null)
        {
            return 0;
        }

        byRefIndexes ??= allocations.Count == 0 ? this : new RefLocalScopes(this, getterRead, []);
        return byRefIndexes.IndexDepth(index);
    }

    /// <summary>
    /// C# lets what a getter returns outlive the block and ends every other value with it. The emitter writes some getter
    /// reads as such a value, such as an enum variant it inlines, and nothing here tells them apart.
    /// So every getter read lasts no longer than what the getter was given, nor than <see cref="getterRead"/>: the depth
    /// <see cref="receiverBound"/> gives the whole source, where a struct's ref-returning member lends for as long as its
    /// receiver lives and a class's indexer lends forever.
    /// </summary>
    private int IndexDepth(IndexExpression index)
    {
        if(receiverBound is null)
        {
            if(forStores && LentSlot(index) is { } slot)
            {
                return SlotDepth(index.Index, slot);
            }

            return !forStores && LendsGetterRead(index) ? GetterDepth(index.Index) : LentDepth([index.Index], index.Indexer?.ParametersList);
        }

        if(index.Indexer?.ParametersList is not [{ Modifier: var modifier }])
        {
            return ValueDepth(index.Index);
        }

        if(modifier.IsScoped || modifier.Direction is not (ByRefDirection.Ref or ByRefDirection.In))
        {
            return LentDepth(index.Index, modifier);
        }

        return Math.Max(ValueDepth(index.Index), index.ParameterType switch
        {
            { } type when ReferenceReceivers.IsLocationOf(index.Index, type) => Depth(index.Index, MethodScope),
            { } type when ReferenceReceivers.IsReadOf(index.Index, type) => RefStructs.Is(index.Index.Type) ? getterRead : Math.Max(getterRead, GetterDepth(index.Index)),
            _ => evaluations.GetValueOrDefault(index.Index),
        });
    }

    private int CallDepth(InvocationExpression call)
    {
        var receiver = call.Signature?.Modifiers.IsStatic == true ? null : Operands.ReceiverOf(call);
        var depth = receiver switch
        {
            null => 0,
            _ when call.Signature is { ClrReceiver: { IsRef: true, IsScoped: false } taken }
                => Math.Max(LentDepth(receiver, taken), ReferenceReceivers.Temporary(call) is null ? 0 : evaluations.GetValueOrDefault(call)),
            _ when call.Signature is { ClrReceiver: { IsRef: false, IsScoped: true } } => 0,
            { Type: StructType { IsRef: false } } when call.Signature is { Modifiers.IsRef: true, ClrReceiver: null } lender
                && !LendsOtherStorage(lender, lender.Modifiers) => Depth(receiver),
            _ => ValueDepth(receiver),
        };

        return Math.Max(depth, LentDepth(call.Arguments, call.Parameters));
    }

    /// <summary>
    /// MIST0268 keeps a Mist struct's member from returning the receiver's own storage, so what it lends outlives the
    /// receiver. A .NET member marked <c>UnscopedRef</c> may return it, and the projection does not record the mark.
    /// </summary>
    private bool LendsOtherStorage(object member, MemberModifiers modifiers)
    {
        return receiverBound is not null && modifiers.IsRef && !ForeignMembers.Is(member);
    }

    private int LentDepth(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters)
    {
        var depth = 0;
        for(var i = 0; i < arguments.Count; i++)
        {
            depth = Math.Max(depth, LentDepth(arguments[i], parameters is not null && i < parameters.Count ? parameters[i].Modifier : default));
        }

        return depth;
    }

    private int LentDepth(Expression argument, ParameterModifier modifier)
    {
        var lent = modifier switch
        {
            { IsScoped: true } or { Direction: not (ByRefDirection.Ref or ByRefDirection.In) } => 0,
            _ when StorageLocations.NotALocation(argument) is not null => evaluations.GetValueOrDefault(argument),
            _ => Depth(argument, MethodScope),
        };
        return modifier is { IsScoped: true, IsRef: false } ? 0 : Math.Max(lent, ValueDepth(argument));
    }
}