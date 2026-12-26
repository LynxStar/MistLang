using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;
using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The trees that name a numbered tuple item where an open pack is in scope. Which element that is follows from
/// the closings, and a tree bound here can add a closing for another, so all of them are bound until none does.
/// Closings of equal width share a C# declaration, so a tree whose reads differ between them becomes a branch for each,
/// a written element tested before a packed one because only its spelling tells the two apart. A tree that is no body cannot
/// branch: an element its closings disagree on has no type there, and may be shown or copied but not choose an overload.
/// </summary>
internal sealed class DeferredTupleReads
{
    private const int Limit = 4096;

    private readonly List<Site> sites = [];

    private TupleReadBinding? current;

    private sealed record Variant(TupleReadBinding Reads, object? Tree, Withheld Diagnostics);

    private sealed record Site(
        IReadOnlyList<IReadOnlyList<TypeParameter>> Declarations, SyntaxNode Node, object Member, MemberType? Owner, Func<object?> Bind, Action<object?>? Place)
    {
        public IMistType? Result { get; init; }

        public bool IsClosed { get; set; }

        public List<Variant> Variants { get; } = [];
    }

    public IMistType Read(TuplePositionType position)
    {
        return current?.Read(position) ?? TupleReadBinding.Written(position);
    }

    public bool TryDefer(Method method, MemberType? owner, BuilderContext context)
    {
        var body = method.Body!;
        var chain = (method as Constructor)?.ChainNode;
        if(Declarations(owner, method, method.DeclaringBlock) is not { Count: > 0 } declarations
            || !(TupleReadBinding.NamesPosition(body.Node) || (chain is not null && TupleReadBinding.NamesPosition(chain))))
        {
            return false;
        }

        sites.Add(new Site(declarations, body.Node, method, owner, bindBody, tree => body.Statements = (IReadOnlyList<Statement>)tree!));
        if(chain is not null)
        {
            sites.Add(new Site(declarations, chain, method, owner, bindChain, Place: null));
        }

        return true;

        object? bindBody()
        {
            BodyBinder.BindDelegate(method, context, bindsChain: false);
            return body.Statements;
        }

        object? bindChain()
        {
            var constructor = (Constructor)method;
            BodyBinder.BindChain(constructor, context);
            return new NewExpression(chain!, constructor.ChainedConstructor?.DeclaringType ?? method.DeclaringType!, constructor.ChainArgumentsList, constructor.ChainedConstructor, [], constructor.ChainParameterTypes);
        }
    }

    public bool TryDefer(PropertyAccessor? accessor, object member, MemberType? owner, ExtensionBlock? block, IMistType? result, Action bind)
    {
        if(accessor is null or { IsAuto: true } || (accessor.Body?.Node ?? accessor.ExpressionBody?.Node) is not { } node
            || Declarations(owner, method: null, block) is not { Count: > 0 } declarations || !TupleReadBinding.NamesPosition(node))
        {
            return false;
        }

        var parked = accessor.ExpressionBody;
        sites.Add(new Site(declarations, node, member, owner, bindAccessor, place) { Result = result });
        return true;

        object? bindAccessor()
        {
            accessor.ExpressionBody = parked;
            bind();
            return (object?)accessor.Body?.Statements ?? accessor.ExpressionBody;
        }

        void place(object? tree)
        {
            accessor.ExpressionBody = tree as Expression;
            if(tree is IReadOnlyList<Statement> statements)
            {
                accessor.Body ??= new Block(new BlockNode());
                accessor.Body.Statements = statements;
            }
        }
    }

    public bool TryDefer(Expression? parked, object member, MemberType owner, Func<Expression, Expression?> bind)
    {
        if(parked?.Node is not { } node || Declarations(owner, method: null, block: null) is not { Count: > 0 } declarations || !TupleReadBinding.NamesPosition(node))
        {
            return false;
        }

        sites.Add(new Site(declarations, node, member, owner, bindInitializer, Place: null));
        return true;

        object? bindInitializer()
        {
            return bind(parked);
        }
    }

    public void Settle(BuilderContext context)
    {
        if(sites.Count == 0)
        {
            return;
        }

        var declarations = sites.SelectMany(site => site.Declarations).Distinct().ToList();
        var answersSlots = sites.Exists(site => site.Member is Method { Modifiers.IsStatic: false } method && method.TypeParametersList.Exists(TupleReadBinding.Open));
        PackClosings closings;
        do
        {
            closings = new PackClosings(context.ProgramModel, declarations, answersSlots);
        }
        while(Pass(branching: true, closings, context) || Pass(branching: false, closings, context));

        foreach(var site in sites)
        {
            if(site.Place is not null && site.Declarations.Any(closings.IsPartial))
            {
                Bind(site, new TupleReadBinding([], isOpaque: true), context);
            }

            Place(site, context);
        }

        Report(context);
        foreach(var tree in sites.SelectMany(site => site.Variants).Where(variant => variant.Reads.IsPartial).Select(variant => variant.Tree).OfType<object>())
        {
            RefuseUntypedChoices(tree, context.Diagnostics);
        }

        foreach(var site in sites)
        {
            context.StorageWrites.MarkComplete(site.Member);
        }
    }

    private bool Pass(bool branching, PackClosings closings, BuilderContext context)
    {
        var grew = false;
        foreach(var site in sites.Where(site => (site.Place is not null) == branching))
        {
            grew |= branching ? Extend(site, closings, context) : Agree(site, closings, context);
        }

        return grew;
    }

    private bool Extend(Site site, PackClosings closings, BuilderContext context)
    {
        var grew = false;
        foreach(var closing in closings.Of(site.Declarations).Take(Limit))
        {
            var reads = new TupleReadBinding([closing]);
            if(site.Variants.Exists(variant => variant.Reads.Covers(reads)))
            {
                continue;
            }

            if(!site.IsClosed)
            {
                site.Variants.Clear();
                site.IsClosed = closing.Bindings.Count > 0;
            }

            Bind(site, reads, context);
            grew = true;
        }

        return grew;
    }

    private bool Agree(Site site, PackClosings closings, BuilderContext context)
    {
        var reads = new TupleReadBinding([.. closings.Of(site.Declarations).Take(Limit)]);
        if(site.Variants.Exists(variant => variant.Reads.Covers(reads)))
        {
            return false;
        }

        site.Variants.Clear();
        Bind(site, reads, context);
        return true;
    }

    private void Bind(Site site, TupleReadBinding reads, BuilderContext context)
    {
        object? tree = null;
        var enclosing = current;
        current = reads;
        try
        {
            var withheld = context.Diagnostics.Withhold(() => tree = site.Bind());
            site.Variants.Add(new Variant(reads, tree, withheld));
        }
        finally
        {
            current = enclosing;
        }
    }

    private static void Place(Site site, BuilderContext context)
    {
        if(site.Place is not { } place)
        {
            return;
        }

        if(site.Variants is [var only])
        {
            place(only.Tree);
            return;
        }

        Statement? joined = null;
        foreach(var variant in site.Variants.OrderBy(variant => variant.Reads.IsPartial).ThenByDescending(variant => variant.Reads.WrittenReads).Reverse())
        {
            var node = site.Node as BlockNode ?? new BlockNode();
            var branch = new Block(node) { Statements = Statements(variant.Tree, site.Result) };
            joined = joined is null || variant.Reads.Condition(site.Node, context) is not { } condition ? branch : new IfStatement(condition, branch, joined);
        }

        context.ProgramModel.RepeatsTrees = true;
        place((IReadOnlyList<Statement>)[joined!]);
    }

    private static IReadOnlyList<Statement> Statements(object? tree, IMistType? result)
    {
        return tree switch
        {
            Expression value when result is not null => [new ReturnStatement(value, result)],
            Expression effect => [new ExpressionStatement(effect)],
            _ => (IReadOnlyList<Statement>)tree!,
        };
    }

    private void Report(BuilderContext context)
    {
        var bag = context.Diagnostics;
        var reported = new HashSet<(DiagnosticNumber, Location)>();

        void replay(IEnumerable<Site> reporting)
        {
            foreach(var variant in reporting.SelectMany(site => site.Variants))
            {
                var added = variant.Diagnostics.Occurrences.Where(occurrence => !reported.Contains((occurrence.Number, occurrence.Location))).ToList();
                added.ForEach(variant.Diagnostics.Replay);
                reported.UnionWith(added.Select(occurrence => (occurrence.Number, occurrence.Location)));
                variant.Diagnostics.Discard();
            }
        }

        replay(sites.Where(site => CloneOf(site) is null));
        reported.UnionWith(bag.Admitted.Select(occurrence => (occurrence.Number, occurrence.Location)));
        CloneDiagnostics.Run(sites.Select(CloneOf).OfType<ConcreteType>().Distinct(), clone => replay(sites.Where(site => ReferenceEquals(CloneOf(site), clone))), bag);
    }

    private static void RefuseUntypedChoices(object tree, DiagnosticBag diagnostics)
    {
        var trees = tree as IEnumerable<object> ?? [tree];
        foreach(var node in trees.SelectMany(BodyWalker.DescendantsAndSelf))
        {
            var chosen = node switch
            {
                InvocationExpression call => call.Method,
                NewExpression creation => creation.Constructor,
                _ => null,
            };
            var arguments = (node as InvocationExpression)?.Arguments ?? (node as NewExpression)?.Arguments ?? [];
            var overloads = chosen is Constructor ? (chosen.DeclaringType as ConcreteType)?.ConstructorsList.Count
                : chosen?.DeclaringType?.MethodsList.Count(method => method.Name == chosen.Name);
            if(overloads is null or < 2 || chosen!.Modifiers is { IsClrProjected: true } or { IsIntrinsic: true })
            {
                continue;
            }

            foreach(var argument in arguments.Select(Operands.Unwrapped).OfType<MemberAccessExpression>())
            {
                if(argument.Type is TuplePositionType position)
                {
                    diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PackElementOfUnknownType, argument.Node, null, new NameValue(argument.MemberName),
                        new NameValue(position.Shape.ElementTypes.OfType<SpreadType>().First().Operand.Name));
                }
            }
        }
    }

    private static ConcreteType? CloneOf(Site site)
    {
        return site.Owner is ConcreteType { CloneSource: not null } clone ? clone : null;
    }

    private static List<IReadOnlyList<TypeParameter>> Declarations(MemberType? owner, Method? method, ExtensionBlock? block)
    {
        var declarations = new List<IReadOnlyList<TypeParameter>>();
        if(method is not null)
        {
            declarations.Add(method.TypeParametersList);
        }

        if(block is not null)
        {
            declarations.Add(block.TypeParametersList);
        }

        for(MistType? type = owner; type is not null; type = type.DeclaringType)
        {
            if(type is IHasTypeParameters generic)
            {
                declarations.Add(generic.TypeParametersList);
            }
        }

        return declarations.FindAll(declaration => declaration.Any(TupleReadBinding.Open));
    }
}