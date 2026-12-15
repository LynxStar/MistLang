using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal sealed class RefLocalScopes
{
    public static RefLocalScopes Empty { get; } = new();

    private readonly Dictionary<LocalVariable, int> declarations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> initializers = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> scoped = new(ReferenceEqualityComparer.Instance);

    public static RefLocalScopes Of(object root)
    {
        var rebinds = BodyWalker.DescendantsAndSelf(root).OfType<RefRebindStatement>().Where(node => node.Local is not null).ToList();
        if(rebinds.Count == 0)
        {
            return Empty;
        }

        var scopes = new RefLocalScopes();
        foreach(var (node, depth) in BodyWalker.DescendantsAndSelf(root, 0, static (node, depth) => node switch
        {
            Block or ForStatement or ForEachStatement or WithBlockStatement or IfStatement or WhileStatement or SwitchArm => depth + 1,
            _ => depth,
        }))
        {
            switch(node)
            {
                case LocalDeclarationStatement declaration:
                    scopes.declarations[declaration.Local] = depth;
                    if(declaration.Local.IsRef && declaration.Initializer is { } initializer)
                    {
                        scopes.initializers[declaration.Local] = initializer;
                    }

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
                    && scopes.Depth(rebind.Source) > scopes.Depth(initializer))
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
        return rebind.Local is { } local && declarations.TryGetValue(local, out var depth) && Depth(rebind.Source) > depth;
    }

    private int Depth(Expression expression)
    {
        return expression switch
        {
            LocalReferenceExpression { Local.Parameter.Modifier.IsRef: true } => 0,
            LocalReferenceExpression { Local: var local } when local.IsRef && !RequiresScoped(local)
                => initializers.TryGetValue(local, out var initializer) ? Depth(initializer) : 0,
            LocalReferenceExpression { Local: var local } => declarations.GetValueOrDefault(local, 1),
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers.IsStatic: false } } access
                when OwnedTypes.IsValueHolder(access.Receiver.Type) => Depth(access.Receiver),
            IndexExpression { Indexer.Modifiers.IsRef: true } index when OwnedTypes.IsValueHolder(index.Receiver.Type) => Depth(index.Receiver),
            IndexExpression index when RefStructs.Is(index.Receiver.Type) => Depth(index.Receiver),
            InvocationExpression { Signature.Modifiers.IsRef: true } call
                => Refinements.BodyHolders.Places(call).Select(Depth).DefaultIfEmpty().Max(),
            ImplicitConversionExpression { Operator: null } converted => Depth(converted.Operand),
            _ => 0,
        };
    }
}