using Mist.ProgramAnalysis.Flow;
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
    public static RefLocalScopes Empty { get; } = new();

    private const int MethodScope = 1;

    private readonly Dictionary<LocalVariable, int> declarations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> initializers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<StackallocExpression, int> allocations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, int> evaluations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, int> held = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> scoped = new(ReferenceEqualityComparer.Instance);

    public static RefLocalScopes Of(object root)
    {
        var rebinds = BodyWalker.DescendantsAndSelf(root).OfType<RefRebindStatement>().Where(node => node.Local is not null).ToList();
        if(rebinds.Count == 0)
        {
            return Empty;
        }

        var scopes = new RefLocalScopes();
        scopes.Read(root, forStores: false);

        // An unscoped C# ref takes its escape scope from its initializer. A scoped ref uses its declaration scope.
        var previous = -1;
        while(previous != scopes.scoped.Count)
        {
            previous = scopes.scoped.Count;
            foreach(var rebind in rebinds)
            {
                var local = rebind.Local!;
                if(scopes.initializers.TryGetValue(local, out var initializer) && !scopes.OutlivesSource(rebind)
                    && scopes.Depth(rebind.Source, MethodScope) > scopes.Depth(initializer, MethodScope))
                {
                    _ = scopes.scoped.Add(local);
                    scopes.held.Clear();
                }
            }
        }

        return scopes;
    }

    /// <summary>
    /// The scopes C# compares when a ref struct is stored in a local of <paramref name="body"/>. Stack memory lasts
    /// until the method returns there, where a rebound ref local is held to the block that allocates it.
    /// </summary>
    public static RefLocalScopes OfStores(object body)
    {
        var scopes = new RefLocalScopes();
        scopes.Read(body, forStores: true);
        return scopes;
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
        return rebind.Local is { } local && declarations.TryGetValue(local, out var depth) && Depth(rebind.Source, MethodScope) > depth;
    }

    private void Read(object root, bool forStores)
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
            MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsStatic: false } } access
                when OwnedTypes.IsValueHolder(access.Receiver.Type) => Depth(access.Receiver),
            IndexExpression index when RefStructs.Is(index.Receiver.Type) => IndexedDepth(index),
            IndexExpression { Indexer.Modifiers.IsRef: true } index when OwnedTypes.IsValueHolder(index.Receiver.Type) => Depth(index.Receiver),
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
            CompoundAssignmentExpression compound => ValueDepth(CompoundAssignments.LongForm(compound)),
            ReplaceExpression replace => ValueDepth(replace.Slot),
            SwitchExpression switched => Math.Min(
                switched.Arms.Select(arm => ValueDepth(arm.Result)).DefaultIfEmpty().Max(), evaluations.GetValueOrDefault(switched)),
            _ => 0,
        };
    }

    private int HeldDepth(LocalVariable local)
    {
        if(!held.TryGetValue(local, out var depth))
        {
            held[local] = depth = initializers.TryGetValue(local, out var initializer) ? ValueDepth(initializer) : 0;
        }

        return depth;
    }

    private int IndexedDepth(IndexExpression index)
    {
        return Math.Max(ValueDepth(index.Receiver), LentDepth([index.Index], index.Indexer?.ParametersList));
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
            { Type: StructType { IsRef: false } } when call.Signature is { Modifiers.IsRef: true, ClrReceiver: null } => Depth(receiver),
            _ => ValueDepth(receiver),
        };

        return Math.Max(depth, LentDepth(call.Arguments, call.Parameters));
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