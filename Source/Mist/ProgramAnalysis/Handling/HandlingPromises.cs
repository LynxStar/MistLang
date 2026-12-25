using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

internal readonly record struct HandlingPromise(object Variable, HandlingKind Kind, TypeParameter Parameter);

internal sealed record BrokenClosing(Expression At, SourceRoot Root, string Member, IMistType Argument, HandlingPromise Promise);

internal sealed record BrokenAnswer(Parameter Kept, string Member, MistType? Answering, AbstractType Owner, HandlingKind Kind);

/// <summary>
/// What the program's readonly variables promise beyond the body that declares them. A generic body cannot say whether its type
/// argument can change, so what it does to such a value is judged where a call closes it. A call that may run any answer to an
/// abstract member trusts the member's own parameters, so each answer has to keep them.
/// </summary>
internal sealed class HandlingPromises
{
    private readonly PurityInference purity;
    private readonly AnalysisScope program;
    private readonly List<(object Member, IReadOnlyList<Parameter> Parameters, AbstractType Owner)> slots;
    private readonly HashSet<object> promising = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HashSet<HandlingPromise>> promises = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<(object Member, HandlingPromise Promise)> pending = new();

    public HandlingPromises(AnalysisScope program, PurityInference purity)
    {
        this.purity = purity;
        this.program = program;
        slots = [.. program.Types.OfType<AbstractType>().SelectMany(SlotsOf)];
        promising.UnionWith(program.Bodies.Where(root => !SourceBodies.IsTrusted(root.Member) && HasReadonlyVariable(root)).Select(root => root.Root));

        foreach(var root in program.Bodies.Where(HoldsReadonlyVariable))
        {
            foreach(var use in purity.Handling.UsesIn(root))
            {
                foreach(var held in use.Held.Where(held => held.OnlyIf is not null && IsPromised(held.Source)))
                {
                    Promise(OwnerOf(held.OnlyIf!, root), new HandlingPromise(held.Source, use.Kind, held.OnlyIf!));
                }
            }
        }

        JudgeAnswers();
        JudgeClosings();
    }

    public List<BrokenClosing> Closings { get; } = [];

    public List<BrokenAnswer> Answers { get; } = [];

    public bool HoldsReadonlyVariable(SourceRoot root)
    {
        return promising.Contains(root.Root);
    }

    public static bool IsPromised(object source)
    {
        return source switch
        {
            Parameter parameter => parameter is { IsFailed: false, IsClrProjected: false, Modifier.IsReadonly: true },
            LocalVariable local => HeldValues.IsSource(local),
            _ => false,
        };
    }

    private void JudgeAnswers()
    {
        foreach(var (slot, parameters, owner) in slots.Where(slot => slot.Parameters.Any(IsPromised)))
        {
            foreach(var answer in purity.AnswersTo(slot, owner))
            {
                var (answering, name, enclosing) = SignatureOf(answer);

                for(var i = 0; i < Math.Min(parameters.Count, answering.Count); i++)
                {
                    var (promised, kept) = (parameters[i], answering[i]);

                    if(!IsPromised(promised))
                    {
                        continue;
                    }

                    var broken = purity.Handling.Of(answer, enclosing).MisusesOf(kept, isInstanceFollowed: false).OrderBy(misuse => misuse.Kind).ToList();

                    if(broken.Exists(misuse => misuse.OnlyIf is null))
                    {
                        Answers.Add(new BrokenAnswer(kept, name, enclosing, owner, broken.Find(misuse => misuse.OnlyIf is null).Kind));
                        continue;
                    }

                    foreach(var misuse in broken)
                    {
                        PromiseThrough(slot, owner, answer, new HandlingPromise(promised, misuse.Kind, misuse.OnlyIf!));
                    }
                }
            }
        }
    }

    private void JudgeClosings()
    {
        if(pending.Count == 0)
        {
            return;
        }

        var answered = slots.SelectMany(slot => purity.AnswersTo(slot.Member, slot.Owner).Select(answer => (Answer: answer, slot.Member, slot.Owner)))
            .ToLookup(entry => entry.Answer, ReferenceEqualityComparer.Instance);
        var calls = program.Bodies.SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root).OfType<Expression>()
                .SelectMany(node => CalledMember.ClosedAt(node, root.Owner).Select(called => (Node: node, Root: root, Called: called))))
            .Where(call => call.Called.Member is not null)
            .ToLookup(call => call.Called.Member!, ReferenceEqualityComparer.Instance);

        while(pending.TryDequeue(out var next))
        {
            foreach(var (_, slot, owner) in answered[next.Member])
            {
                PromiseThrough(slot, owner, next.Member, next.Promise);
            }

            foreach(var (node, root, called) in calls[next.Member])
            {
                var argument = called.Closing.Apply(next.Promise.Parameter, interner: null);
                var deciding = next.Promise.Kind is HandlingKind.Formatted
                    ? purity.Handling.FormattedBy(argument)
                    : purity.Handling.Changeability.Closed(next.Promise.Parameter, called.Closing);

                foreach(var open in deciding)
                {
                    if(open is not null)
                    {
                        Promise(OwnerOf(open, root), next.Promise with { Parameter = open });
                    }
                    else
                    {
                        Closings.Add(new BrokenClosing(node, root, called.Name, argument, next.Promise));
                    }
                }
            }
        }
    }

    private void PromiseThrough(object slot, AbstractType owner, object answer, HandlingPromise promise)
    {
        var position = answer is Method answering ? answering.TypeParametersList.IndexOf(promise.Parameter) : -1;
        IEnumerable<TypeParameter> closed = position >= 0 && slot is Method { TypeParametersList: var own } && position < own.Count ? [own[position]] : owner.TypeParametersList;

        foreach(var parameter in closed)
        {
            Promise(slot, promise with { Parameter = parameter });
        }
    }

    private void Promise(object member, HandlingPromise promise)
    {
        if(!promises.TryGetValue(member, out var made))
        {
            promises[member] = made = [];
        }

        if(made.Add(promise))
        {
            pending.Enqueue((member, promise));
        }
    }

    private static object OwnerOf(TypeParameter parameter, SourceRoot root)
    {
        return BodyWalker.DescendantsAndSelf(root.Root).OfType<LocalFunctionStatement>().Select(function => function.Function)
            .FirstOrDefault(function => function.TypeParametersList.Contains(parameter)) ?? HandlingSignatures.MemberOf(root);
    }

    private static IEnumerable<(object Member, IReadOnlyList<Parameter> Parameters, AbstractType Owner)> SlotsOf(AbstractType owner)
    {
        foreach(var method in owner.MethodsList.Where(method => !method.Modifiers.IsStatic))
        {
            yield return (method, method.ParametersList, owner);
        }

        foreach(var indexer in owner.IndexersList)
        {
            foreach(var accessor in new[] { indexer.Getter, indexer.Setter }.OfType<PropertyAccessor>())
            {
                yield return (accessor, indexer.ParametersList, owner);
            }
        }
    }

    private (IReadOnlyList<Parameter> Parameters, string Name, MistType? Enclosing) SignatureOf(object answer)
    {
        if(answer is Method method)
        {
            return (method.ParametersList, method.Name, method.DeclaringType);
        }

        return program.Types.OfType<MemberType>().SelectMany(type => type.IndexersList)
            .FirstOrDefault(indexer => ReferenceEquals(indexer.Getter, answer) || ReferenceEquals(indexer.Setter, answer)) is { } found
            ? (found.ParametersList, "this[]", found.DeclaringType)
            : ([], "", null);
    }

    private static bool HasReadonlyVariable(SourceRoot root)
    {
        var parameters = root.Member switch
        {
            Method method => method.ParametersList,
            Indexer indexer => indexer.ParametersList,
            _ => [],
        };

        return parameters.Exists(IsPromised) || BodyWalker.DescendantsAndSelf(root.Root).Any(node => node switch
        {
            LocalDeclarationStatement declaration => IsPromised(declaration.Local),
            TupleDeconstructionStatement deconstruction => deconstruction.Targets.Any(IsPromised),
            LocalFunctionStatement function => function.Function.ParametersList.Exists(IsPromised),
            _ => false,
        });
    }
}