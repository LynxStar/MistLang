using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The trees that name a numbered tuple item where an open pack is in scope. Which element that is follows from
/// the closings, and a tree bound here can add a closing for another, so all of them are bound until none does.
/// Closings of equal width share a C# declaration, so a tree whose reads differ between them becomes a branch for each,
/// a written element tested before a packed one because only its spelling tells the two apart. A tree that is no body cannot
/// branch: an element its closings disagree on has no type there, and may be shown or copied but not choose an overload.
/// Nor has a position whose own reads keep building closings with a larger element for it.
/// </summary>
internal sealed class DeferredTupleReads
{
    private const int GrowingPasses = 3;

    private const int FlatBranches = 64;

    private const int GrowingSize = 64;

    private readonly List<Site> sites = [];

    private TupleReadBinding? current;

    private sealed class Growth(TuplePositionType position)
    {
        public TuplePositionType Position { get; } = position;

        public int Largest { get; set; }

        public int Total { get; set; }

        public int Passes { get; set; }
    }

    private sealed record Variant(TupleReadBinding Reads, object? Tree, Withheld Diagnostics);

    private sealed record Site(
        IReadOnlyList<IReadOnlyList<TypeParameter>> Declarations, SyntaxNode Node, object Member, MemberType? Owner, Func<object?> Bind, Action<object?>? Place)
    {
        public IMistType? Result { get; init; }

        public bool IsClosed { get; set; }

        public bool NeedsTypes { get; set; }

        public List<Variant> Variants { get; } = [];

        public List<Growth> Growing { get; } = [];

        public List<TuplePositionType> Untyped { get; } = [];
    }

    public ArgumentBinder.BoundArguments ForOverloads(
        ArgumentBinder.BoundArguments bound, IReadOnlyList<Method> candidates, ConstructedType? receiver, IReadOnlyList<IMistType>? typeArguments, TypeInterner interner)
    {
        if(current is null || !bound.Arguments.Any(argument => argument.Type is TuplePositionType)
            || candidates.All(candidate => candidate.Modifiers is { IsClrProjected: true } or { IsIntrinsic: true })
            || OverloadResolution.Select(candidates, bound.Arguments, receiver, typeArguments, interner, bound.WrittenRef).Selected is null)
        {
            return bound;
        }

        var arguments = bound.Arguments.ToArray();
        for(var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if(argument.Type is TuplePositionType position && !bound.WrittenRef[index]
                && current.Read(position) is { } element and not TuplePositionType)
            {
                arguments[index] = new ImplicitConversionExpression(argument.Node, argument, element, []);
            }
        }

        return bound with { Arguments = arguments };
    }

    public IMistType MemberType(TuplePositionType position)
    {
        return current?.MemberType(position) ?? TupleReadBinding.Written(position);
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
            Place(site, context);
        }

        Report(context);
        foreach(var site in sites)
        {
            foreach(var (node, position, method, arguments) in site.Variants.Where(variant => variant.Reads.IsPartial)
                .SelectMany(variant => UntypedChoices(variant.Tree, projected: false)))
            {
                if(method is not null && SameChoice(site, closings, position, method, arguments, context))
                {
                    continue;
                }

                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PackElementOfUnknownType, node, null, new NameValue(position.Name),
                    new NameValue(position.Shape.ElementTypes.OfType<SpreadType>().First().Operand.Name));
            }
        }

        foreach(var site in sites)
        {
            context.StorageWrites.MarkComplete(site.Member);
        }
    }

    private static bool SameChoice(Site site, PackClosings closings, TuplePositionType position, Method method, IReadOnlyList<Expression> arguments, BuilderContext context)
    {
        if(method.DeclaringType is not { TypeParametersList.Count: 0 } owner
            || site.Untyped.Exists(other => TupleReadBinding.SamePosition(other, position)))
        {
            return false;
        }

        var candidates = method is Constructor && owner is ConcreteType concrete
            ? concrete.ConstructorsList.Where(candidate => !candidate.Modifiers.IsStatic).Cast<Method>().ToList()
            : owner.MethodsList.FindAll(other => other.Name == method.Name);
        var hidden = false;
        foreach(var closing in closings.Of(site.Declarations))
        {
            var element = TupleReadBinding.Element(closing, position);
            if(element is null or TuplePositionType)
            {
                return false;
            }

            var inaccessible = TupleReadBinding.Hidden(element, site.Owner);
            if(inaccessible || site.Place is null)
            {
                hidden |= inaccessible;
                var actual = new List<Expression>();
                foreach(var argument in arguments.Select(Operands.Unwrapped))
                {
                    if(argument.Type is not TuplePositionType slot)
                    {
                        actual.Add(argument);
                        continue;
                    }

                    if(TupleReadBinding.Element(closing, slot) is not { } type || type is TuplePositionType)
                    {
                        return false;
                    }

                    actual.Add(new DefaultExpression(argument.Node, type));
                }

                var choice = OverloadResolution.Select(candidates, actual, null, null, context.ProgramModel.TypeInterner);
                if(!ReferenceEquals(method, choice.Selected))
                {
                    return false;
                }
            }
        }

        return hidden;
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
        var bound = site.Variants.Count;
        var grew = false;
        foreach(var closing in closings.Of(site.Declarations))
        {
            if(site.Variants is [var only] && !only.Reads.DependsOnClosing)
            {
                break;
            }

            var reads = new TupleReadBinding([closing], site.Untyped, site.Owner);
            if(site.Variants.Exists(variant => variant.Reads.Covers(reads)))
            {
                continue;
            }

            if(!site.IsClosed)
            {
                site.Variants.Clear();
                bound = 0;
                site.IsClosed = closing.Bindings.Count > 0;
            }

            Bind(site, reads, context);
            grew = true;
            if(site.Variants.Count > FlatBranches && !site.NeedsTypes)
            {
                ShareTree(site, closing, context);
            }
        }

        if(FindEndless(site, site.Variants.Skip(bound)))
        {
            site.Variants.Clear();
        }

        return grew;
    }

    private static bool FindEndless(Site site, IEnumerable<Variant> added)
    {
        var known = site.Untyped.Count;
        var sizes = added.SelectMany(variant => variant.Reads.Sizes).ToList();
        foreach(var growth in site.Growing)
        {
            var read = sizes.Where(read => TupleReadBinding.SamePosition(read.Position, growth.Position)).Select(read => read.Size).ToList();
            growth.Total += read.Sum();
            if(read.Count == 0 || read.Max() <= growth.Largest)
            {
                continue;
            }

            growth.Largest = read.Max();
            if(++growth.Passes >= GrowingPasses && growth.Total > GrowingSize)
            {
                site.Untyped.Add(growth.Position);
            }
        }

        foreach(var read in sizes.OrderByDescending(read => read.Size).Where(read => !site.Growing.Exists(growth => TupleReadBinding.SamePosition(read.Position, growth.Position))))
        {
            site.Growing.Add(new Growth(read.Position) { Largest = read.Size });
        }

        return site.Untyped.Count > known;
    }

    private bool Agree(Site site, PackClosings closings, BuilderContext context)
    {
        var reads = new TupleReadBinding([.. closings.Of(site.Declarations)], owner: site.Owner);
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

        var node = site.Node as BlockNode ?? new BlockNode();
        var branches = site.Variants.OrderBy(variant => variant.Reads.IsPartial).ThenByDescending(variant => variant.Reads.WrittenReads)
            .Select(variant => (Condition: variant.Reads.Condition(site.Node, context), Branch: new Block(node) { Statements = Statements(variant.Tree, site.Result) })).ToList();
        if(branches.Count > FlatBranches)
        {
            var boolean = context.Resolver.LookupWellKnown(WellKnownTypes.Boolean);
            branches = [.. branches.Chunk((int)Math.Sqrt(branches.Count)).Select(chunk => (
                Condition: chunk.Select(branch => branch.Condition).Aggregate((tested, test) => tested is null || test is null ? null
                    : new BinaryExpression(site.Node, tested, BinaryOperatorKind.LogicalOr, test, boolean)),
                Branch: new Block(node) { Statements = [Joined(chunk)] }))];
        }

        context.ProgramModel.RepeatsTrees = true;
        place((IReadOnlyList<Statement>)[Joined(branches)]);
    }

    private static Statement Joined(IEnumerable<(Expression? Condition, Block Branch)> branches)
    {
        return branches.Reverse().Aggregate((Statement?)null, (joined, tested) =>
            joined is null || tested.Condition is null ? tested.Branch : new IfStatement(tested.Condition, tested.Branch, joined))!;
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

    private static IEnumerable<(SyntaxNode Node, TuplePositionType Position, Method? Method, IReadOnlyList<Expression> Arguments)> UntypedChoices(object? tree, bool projected)
    {
        var trees = tree as IEnumerable<object> ?? (tree is null ? [] : [tree]);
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
            if(overloads is null or < 2 || (!projected && chosen!.Modifiers is { IsClrProjected: true } or { IsIntrinsic: true }))
            {
                continue;
            }

            foreach(var argument in arguments.Select(Operands.Unwrapped).Where(argument => projected || argument.Type is not FunctionType))
            {
                if(TypeParameterOccurrences.In(argument.Type).OfType<TuplePositionType>().FirstOrDefault() is { } position)
                {
                    yield return (argument.Node, position, argument.Type is TuplePositionType ? chosen : null, arguments);
                }
            }
        }
    }

    /// <summary>
    /// One tree that leaves the elements untyped answers every closing alike when nothing in it depends on their types.
    /// </summary>
    private void ShareTree(Site site, TypeSubstitution closing, BuilderContext context)
    {
        site.NeedsTypes = true;
        if(site.Variants.Exists(variant => variant.Diagnostics.Occurrences.Any()))
        {
            return;
        }

        var positions = new List<TuplePositionType>();
        foreach(var (position, _) in site.Variants.SelectMany(variant => variant.Reads.Sizes))
        {
            if(!positions.Exists(other => TupleReadBinding.SamePosition(other, position)))
            {
                positions.Add(position);
            }
        }

        Bind(site, new TupleReadBinding([closing], positions, site.Owner), context);
        var shared = site.Variants[^1];
        if(shared.Diagnostics.Occurrences.Any() || UntypedChoices(shared.Tree, projected: true).Any())
        {
            shared.Diagnostics.Discard();
            _ = site.Variants.Remove(shared);
            return;
        }

        site.Variants.ForEach(variant => variant.Diagnostics.Discard());
        site.Variants.Clear();
        site.Variants.Add(shared);
        site.Untyped.Clear();
        site.Untyped.AddRange(positions);
        site.NeedsTypes = false;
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