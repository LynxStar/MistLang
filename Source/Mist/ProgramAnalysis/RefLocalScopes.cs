using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed class RefLocalScopes
{
    public static RefLocalScopes Empty { get; } = new(null, compounds: null);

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
    private readonly IEmittedConversions? conversions;

    private IEmittedConversions Emitted => conversions ?? throw new InvalidOperationException("Reference arguments require emitted conversions.");
    private RefLocalScopes? byRefIndexes;
    private HashSet<Expression> lentReads = [];
    private HashSet<Expression>? storedSlots;

    private RefLocalScopes(IEmittedConversions? conversions, CompoundAssignments? compounds, bool forStores = false)
    {
        this.conversions = conversions;
        this.compounds = compounds;
        this.forStores = forStores;
    }

    private RefLocalScopes(RefLocalScopes receiverBound)
    {
        this.receiverBound = receiverBound;
        conversions = receiverBound.conversions;
        compounds = receiverBound.compounds;
        declarations = receiverBound.declarations;
        initializers = receiverBound.initializers;
        allocations = receiverBound.allocations;
        evaluations = receiverBound.evaluations;
    }

    private RefLocalScopes(RefLocalScopes outer, int getterRead, Dictionary<StackallocExpression, int> allocations)
    {
        receiverBound = outer.receiverBound;
        conversions = outer.conversions;
        compounds = outer.compounds;
        declarations = outer.declarations;
        initializers = outer.initializers;
        evaluations = outer.evaluations;
        scoped = outer.scoped;
        this.allocations = allocations;
        this.getterRead = getterRead;
    }

    public static RefLocalScopes Of(IEmittedConversions? conversions, object root, CompoundAssignments? compounds = null)
    {
        var rebinds = BodyWalker.DescendantsAndSelf(root).OfType<RefRebindStatement>().Select(SourceBinding.Of).OfType<SourceBinding>().ToList();
        if(rebinds.Count == 0)
        {
            return Empty;
        }

        var scopes = new RefLocalScopes(conversions, compounds ?? new CompoundAssignments());
        scopes.Read(root);
        scopes.Settle(rebinds);
        var settled = new RefLocalScopes(scopes);
        settled.Settle(rebinds);
        settled.lentReads = BodyWalker.DescendantsAndSelf(root).OfType<IndexExpression>().Where(settled.LendsGetterRead)
            .Select(index => Operands.Unwrapped(index.Index)).ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
        return settled;
    }

    /// <summary>
    /// The scopes C# compares when a ref struct is stored in a local of <paramref name="body"/>. Stack memory lasts
    /// until the method returns there, where a rebound ref local is held to the block that allocates it.
    /// </summary>
    public static RefLocalScopes OfStores(IEmittedConversions conversions, object body, CompoundAssignments compounds)
    {
        var scopes = new RefLocalScopes(conversions, compounds, forStores: true);
        scopes.Read(body);
        return scopes;
    }

    /// <summary>
    /// The class slot reads that a stored ref struct of <paramref name="root"/> outlives the block of. The analysis
    /// lets them last as long as the object does, so the backend has to write each one as storage that does.
    /// </summary>
    public static IReadOnlySet<Expression> StoredSlots(IEmittedConversions? conversions, object root, CompoundAssignments compounds)
    {
        var slots = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var scopes = new RefLocalScopes(conversions, compounds, forStores: true) { storedSlots = slots };
        scopes.Read(root);
        var outlives = false;
        foreach(var (target, value) in BodyWalker.DescendantsAndSelf(root).SelectMany(node => WriteEffects.Escaping(node, compounds)))
        {
            outlives |= scopes.OutlivesValue(target, value);
        }

        return outlives ? slots : new HashSet<Expression>();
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
        return SourceBinding.Of(rebind) is { } binding && OutlivesSource(binding);
    }

    private bool OutlivesSource(SourceBinding binding)
    {
        return declarations.TryGetValue(binding.Local, out var depth) && SourceDepth(binding.Source) > depth;
    }

    private void Settle(List<SourceBinding> rebinds)
    {
        // An unscoped C# ref takes its escape scope from its initializer. A scoped ref uses its declaration scope.
        var previous = -1;
        while(previous != scoped.Count)
        {
            previous = scoped.Count;
            foreach(var rebind in rebinds)
            {
                var local = rebind.Local;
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
        return SourcePlace.Of(expression) switch
        {
            { Local.Parameter.Modifier.IsRef: true } => 0,
            { Local: { } local } when local.IsRef && !RequiresScoped(local)
                => initializers.TryGetValue(local, out var initializer) ? Depth(initializer, receiver) : 0,
            { Local: { } local } => declarations.GetValueOrDefault(local, MethodScope),
            { Site: ThisExpression self } when OwnedTypes.IsValue(self.Type) => receiver,
            { ImplicitValueOwner: not null } => receiver,
            { Property.Modifiers.IsStatic: false, Receiver: { } accessed } when RefStructs.Is(accessed.Type)
                => ValueDepth(accessed),
            { ValueHolder: { } held } => Depth(held, receiver),
            { Property: { Modifiers.IsStatic: false } property, Receiver: { } accessed }
                when OwnedTypes.IsValueHolder(accessed.Type) && !LendsOtherStorage(property, property.Modifiers) => Depth(accessed),
            { Index: { } index } when RefStructs.Is(index.Receiver.Type) => IndexedDepth(index),
            { Index: { } index, Indexer: { Modifiers.IsRef: true } indexer }
                => OwnedTypes.IsValueHolder(index.Receiver.Type) && !LendsOtherStorage(indexer, indexer.Modifiers)
                    ? Depth(index.Receiver) : ByRefIndexDepth(index),
            { ReturnsRef: true, Call: { } call } => CallDepth(call),
            { Site: ImplicitConversionExpression { Operator: null } converted } => Depth(converted.Operand, receiver),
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
            _ when SourcePlace.Of(expression).InstanceReceiver is { } instance
                => ValueDepth(instance),
            ExtensionPropertyAccessExpression extension => ValueDepth(extension.Receiver),
            IndexExpression index => IndexedDepth(index),
            BinaryExpression binary => LentDepth([binary.Left, binary.Right], binary.Operator?.ParametersList),
            UnaryExpression unary => LentDepth([unary.Operand], unary.Operator?.ParametersList),
            ImplicitConversionExpression conversion => ValueDepth(conversion.Operand),
            CastExpression cast => ValueDepth(cast.Operand),
            AsExpression converted => ValueDepth(converted.Operand),
            _ when SourceWrite.Yielded(expression) is { } yielded => ValueDepth(yielded),
            CompoundAssignmentExpression compound => ValueDepth(compounds?.LongForm(compound) ?? CompoundAssignments.Expand(compound)),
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
    private bool LendsGetterRead(IndexExpression index)
    {
        return ArgumentInput.SingleIndex(index)?.Modifier.Direction is ByRefDirection.Ref or ByRefDirection.In && index.ParameterType is { } type
            && ReferenceReceivers.IsGetterRead(Emitted, index.Index, type);
    }

    private Expression? LentSlot(IndexExpression index)
    {
        return LendsGetterRead(index) ? ReferenceReceivers.ClassSlot(Emitted, index.Index, index.ParameterType!) : null;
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
        if(receiverBound is null || index.ParameterTypes is not null)
        {
            if(forStores && LentSlot(index) is { } slot)
            {
                return SlotDepth(index.Index, slot);
            }

            return !forStores && LendsGetterRead(index) ? GetterDepth(index.Index) : LentDepth(index.Arguments, index.Indexer?.ParametersList);
        }

        if(ArgumentInput.SingleIndex(index) is not { Modifier: var modifier })
        {
            return ValueDepth(index.Index);
        }

        if(modifier.IsScoped || modifier.Direction is not (ByRefDirection.Ref or ByRefDirection.In))
        {
            return LentDepth(index.Index, modifier);
        }

        return Math.Max(ValueDepth(index.Index), index.ParameterType switch
        {
            { } type when ReferenceReceivers.IsLocationOf(Emitted, index.Index, type) => Depth(index.Index, MethodScope),
            { } type when ReferenceReceivers.IsReadOf(Emitted, index.Index, type) => RefStructs.Is(index.Index.Type) ? getterRead : Math.Max(getterRead, GetterDepth(index.Index)),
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
        foreach(var input in ArgumentInput.Bind(arguments, parameters))
        {
            depth = Math.Max(depth, LentDepth(input.Source, input.Modifier));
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