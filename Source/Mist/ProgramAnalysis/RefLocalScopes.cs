using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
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
    private readonly Dictionary<Expression, int> expressionScopes = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> scoped = new(ReferenceEqualityComparer.Instance);

    public static RefLocalScopes Of(object root)
    {
        var rebinds = BodyWalker.DescendantsAndSelf(root).OfType<RefRebindStatement>().Where(node => node.Local is not null).ToList();
        if(rebinds.Count == 0)
        {
            return Empty;
        }

        var scopes = new RefLocalScopes();
        foreach(var (node, (depth, stackallocDepth)) in BodyWalker.DescendantsAndSelf(root, (Depth: 0, StackallocDepth: 0), static (node, scope) => node switch
        {
            Block or ForStatement or ForEachStatement or WithBlockStatement or IfStatement or WhileStatement => (scope.Depth + 1, scope.Depth + 1),
            SwitchArm => (scope.Depth + 1, scope.StackallocDepth),
            _ => scope,
        }))
        {
            switch(node)
            {
                case LocalDeclarationStatement declaration:
                    scopes.declarations[declaration.Local] = depth;
                    if((declaration.Local.IsRef || FrameScopes.IsSpan(declaration.Local.Type)) && declaration.Initializer is { } initializer)
                    {
                        scopes.initializers[declaration.Local] = initializer;
                    }

                    break;

                case StackallocExpression allocation:
                    scopes.expressionScopes[allocation] = stackallocDepth;
                    break;

                case InvocationExpression call:
                    scopes.expressionScopes[call] = depth;
                    break;

                case TupleDeconstructionStatement deconstruction:
                    foreach(var local in deconstruction.Targets)
                    {
                        scopes.declarations[local] = depth;
                    }

                    break;

                case ForEachStatement loop:
                    scopes.declarations[loop.Variable] = depth + 1;
                    break;

                case WithBlockStatement { Binding: { } local }:
                    scopes.declarations[local] = depth;
                    break;

                case Pattern { Binding: { } local }:
                    scopes.declarations[local] = depth;
                    break;
            }
        }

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
                }
            }
        }

        return scopes;
    }

    public bool RequiresScoped(LocalVariable local)
    {
        return scoped.Contains(local);
    }

    public bool OutlivesSource(RefRebindStatement rebind)
    {
        return rebind.Local is { } local && declarations.TryGetValue(local, out var depth) && Depth(rebind.Source, MethodScope) > depth;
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
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } } access
                when OwnedTypes.IsValueHolder(access.Receiver.Type) => Depth(access.Receiver, receiver),
            MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsStatic: false } } access
                when OwnedTypes.IsValueHolder(access.Receiver.Type) => Depth(access.Receiver),
            IndexExpression index when FrameScopes.IsSpan(index.Receiver.Type) => ValueDepth(index.Receiver, Depth(index.Receiver)),
            IndexExpression { Indexer.Modifiers.IsRef: true } index when OwnedTypes.IsValueHolder(index.Receiver.Type) => Depth(index.Receiver),
            IndexExpression index when RefStructs.Is(index.Receiver.Type) => Depth(index.Receiver),
            InvocationExpression { Signature.Modifiers.IsRef: true } call => CallDepth(call),
            ImplicitConversionExpression { Operator: null } converted => Depth(converted.Operand, receiver),
            _ => 0,
        };
    }

    private int ValueDepth(Expression expression, int fallback)
    {
        return expression switch
        {
            StackallocExpression allocation => expressionScopes.GetValueOrDefault(allocation, fallback),
            LocalReferenceExpression { Local: { IsRef: false } local } when initializers.TryGetValue(local, out var initializer)
                => ValueDepth(initializer, Depth(expression)),
            LocalReferenceExpression { Local: { IsRef: false, Parameter: not null } } => 0,
            LocalReferenceExpression => Depth(expression),
            NewExpression { Arguments: [var array, ..], Constructor.ParametersList: [var parameter, ..] }
                when FrameScopes.IsSpan(expression.Type) && !parameter.Modifier.IsRef && IsArray(array) => 0,
            ImplicitConversionExpression { Operand: var operand } when IsArray(operand) => 0,
            ImplicitConversionExpression conversion when RefStructs.Is(conversion.Operand.Type)
                => ValueDepth(conversion.Operand, fallback),
            IndexExpression { Slice: not null, Receiver: var receiver } when FrameScopes.IsSpan(receiver.Type)
                => ValueDepth(receiver, fallback),
            InvocationExpression { Signature: not null } call => CallDepth(call),
            SwitchExpression switched => switched.Arms.Select(arm => ValueDepth(arm.Result, fallback)).DefaultIfEmpty(fallback).Max(),
            _ => fallback,
        };
    }

    private int CallDepth(InvocationExpression call)
    {
        var fallback = expressionScopes.GetValueOrDefault(call, 1);
        var receiver = call.Signature?.Modifiers.IsStatic == true ? null : Operands.ReceiverOf(call);
        var depth = receiver switch
        {
            { Type: StructType } when call.Signature?.Modifiers.IsRef == true => Depth(receiver),
            not null when RefStructs.Is(receiver.Type) => ValueDepth(receiver, fallback),
            _ => 0,
        };

        var parameters = call.Parameters;
        for(var i = 0; parameters is not null && i < call.Arguments.Count && i < parameters.Count; i++)
        {
            var argument = call.Arguments[i];
            var modifier = parameters[i].Modifier;
            if(modifier.Direction != ByRefDirection.None)
            {
                depth = Math.Max(depth, Depth(argument, modifier.IsScoped || modifier.Direction == ByRefDirection.Out ? 0 : MethodScope));
            }

            if(RefStructs.Is(argument.Type))
            {
                depth = Math.Max(depth, ValueDepth(argument, fallback));
            }
        }

        return depth;
    }

    private static bool IsArray(Expression expression)
    {
        return Requirement.Unrefined(expression.Type) is ConstructedType { Definition.FullyQualifiedName: var name }
            && name == WellKnownTypes.Array.FullyQualifiedName;
    }
}