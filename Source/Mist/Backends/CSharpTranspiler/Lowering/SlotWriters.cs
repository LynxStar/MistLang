using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The async slots a struct of the program answers with a member that writes it. A call reaches that member on the storage
/// it is made on: through a type parameter the caller lends its variable, a field or an element (<see cref="IsLent"/>), and
/// through an abstract the interface hands over the box the value sits in (<see cref="IsBoxed"/>). The instance form C#
/// would dispatch to runs on a copy, since an async body cannot keep <c>this</c> by reference across an await.
/// </summary>
internal static class SlotWriters
{
    [field: ThreadStatic]
    public static Uses? InScope { get; internal set; }

    public static bool Contains(Method slot)
    {
        return InScope?.Answers.Exists(answer => ReferenceEquals(answer.Slot, slot)) == true;
    }

    public static bool IsLent(Method slot)
    {
        return InScope?.Lent.Contains(slot) == true;
    }

    public static bool IsBoxed(Method slot)
    {
        return InScope?.Boxed.Contains(slot) == true;
    }

    public static string? BoxedName(Method? method, IMistType? held)
    {
        return InScope is { Boxed.Count: > 0 } && AsyncSlotReceiver.Slot(method) is { } slot && IsBoxed(slot) && HeldAbstract(held) is not null
            ? AsyncSlotReceiver.BoxedName(slot) : null;
    }

    public static IEnumerable<object> Lending()
    {
        return InScope?.Answers.Where(answer => IsLent(answer.Slot) || (IsBoxed(answer.Slot) && answer.Restated is null))
            .Select(answer => (object)AsyncPromotion.Declaration(answer.Member)) ?? [];
    }

    public static List<Answer> CellDefaultsOf(object member)
    {
        return InScope?.Answers.FindAll(answer => answer.Restated is not null && ReferenceEquals(answer.Member, member)) ?? [];
    }

    public static Uses Of(Model model)
    {
        var answers = EmittedSources.Types(model).OfType<StructType>().SelectMany(AsyncSlotReceiver.Answers).ToList();
        var uses = new Uses(answers, new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance));
        if(answers.Count == 0)
        {
            return uses;
        }

        var written = answers.Select(answer => answer.Slot).ToHashSet<Method>(ReferenceEqualityComparer.Instance);
        var called = new HashSet<Method>(ReferenceEqualityComparer.Instance);
        var constrained = new HashSet<Method>(ReferenceEqualityComparer.Instance);
        var held = new HashSet<AbstractType>(ReferenceEqualityComparer.Instance);
        foreach(var source in EmittedSources.Bodies(model))
        {
            foreach(var expression in BodyWalker.DescendantsAndSelf(source.Root).OfType<Expression>())
            {
                if(HeldAbstract(expression.Type) is { } type)
                {
                    _ = held.Add(type);
                }

                var (method, receiver) = expression switch
                {
                    InvocationExpression call => (call.Method, Operands.ReceiverOf(call)),
                    FunctionReferenceExpression group => (group.Method, group.Receiver),
                    _ => default,
                };
                if((method?.SourceDeclaration ?? method) is not { } slot || !written.Contains(slot))
                {
                    continue;
                }

                if(receiver is null ? source.Owner is AbstractType : HeldAbstract(receiver.Type) is not null)
                {
                    _ = called.Add(slot);
                }
                else if(receiver is not null && Requirement.Unrefined(receiver.Type) is TypeParameter)
                {
                    _ = constrained.Add(slot);
                    if(AsyncReceiverLoans.NamesInnerStorage(receiver))
                    {
                        _ = uses.Lent.Add(slot);
                    }
                }
            }
        }

        var reached = AbstractInheritance.Reached(held, interner: null).Select(each => each.Definition).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        called.UnionWith(constrained.Where(slot => reached.Contains(slot.DeclaringType!)));
        uses.Boxed.UnionWith(answers.Where(answer => answer.Restated is null).Select(answer => answer.Slot).Where(called.Contains));
        return uses;
    }

    private static AbstractType? HeldAbstract(IMistType? type)
    {
        return type is null ? null : PurityJudge.DefinitionOf(OptionalUnion.InnerType(type) ?? type) as AbstractType;
    }

    internal sealed record Uses(List<Answer> Answers, HashSet<Method> Lent, HashSet<Method> Boxed);

    internal sealed record Answer(StructType Owner, IMistType Closing, TypeSubstitution Substitution, Method Slot, Method Member, string Name, TypeSubstitution? Target, RestatedDefault? Restated)
    {
        public IDisposable Restating()
        {
            return QualifiedCall.Restating(Owner, Slot, Restated!.Path, hasCell: true);
        }
    }
}