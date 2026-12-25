using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The defaults a struct restates that write it through a member taking its storage: an async one through a member a <c>with</c>
/// block maps, a synchronous one through any async member. The instance form cannot hand such a member the struct itself, so
/// each has a second form that takes the storage, and a call that has storage to lend uses it
/// (<see cref="AsyncStructReceiver.HasStorageForm"/>). A synchronous one must not copy the struct and store it back instead,
/// since a callback can write the original meanwhile. <see cref="Entry.Member"/> stands for that form, declared on the struct.
/// A struct's body is emitted again in each struct that derives from it, where a call runs that struct's own form (<see cref="Alternatives"/>).
/// </summary>
internal static class StoredDefaults
{
    [field: ThreadStatic]
    public static IReadOnlyList<Entry>? InScope { get; internal set; }

    public static IReadOnlyList<Entry> Asynchronous(IEnumerable<StructType> receivers)
    {
        return Of(receivers, (receiver, restated) => restated.Method.Modifiers.IsAsync
            && !AsyncStructReceiver.RequiresLocation(restated.Method, receiver) && Writes(receiver, restated));
    }

    public static IReadOnlyList<Entry> Synchronous(IEnumerable<StructType> receivers)
    {
        return Of(receivers, (receiver, restated) => restated.Method.Modifiers is { IsAsync: false, IsRef: false }
            && !InScope!.Any(entry => ReferenceEquals(entry.Receiver, receiver) && ReferenceEquals(entry.Restated.Method, restated.Method)
                && ContextKeys.Same(entry.Restated.Closing, restated.Closing)) && LendsStorage(receiver, restated));
    }

    private static IReadOnlyList<Entry> Of(IEnumerable<StructType> receivers, Func<StructType, RestatedDefault, bool> applies)
    {
        return [.. receivers.Where(receiver => receiver is { IsRef: false, IsReadonly: false })
            .SelectMany(receiver => DefaultMemberDuplication.For(receiver, receiver.MethodsList), (receiver, restated) => (receiver, restated))
            .Where(each => each.restated is { Explicit: false, NeedsAsyncStorage: false } && applies(each.receiver, each.restated))
            .Select(each => new Entry(Declared(each.restated.Method, each.receiver), each.receiver, each.restated))];
    }

    public static Method? Called(IMistType receiver, Method selected, IMistType? closing)
    {
        if(InScope is not { Count: > 0 })
        {
            return null;
        }

        var substitution = TypeSubstitution.ForReceiver(receiver as ConstructedType);
        var definition = (receiver as ConstructedType)?.Definition ?? receiver;
        var entries = InScope.Where(entry => ReferenceEquals(entry.Receiver, definition) && ReferenceEquals(entry.Restated.Method, selected.SourceDeclaration ?? selected)
            && (closing is null || ContextKeys.Same(substitution.Apply(entry.Restated.Closing, interner: null), closing))
            && (entry.Restated.CalledFrom is null || IsKeptForWriter(entry))
            && !ConstructionLowering.TracksAbstractDispatch(entry.Restated.Method)).ToList();
        var answering = entries.Exists(IsKeptForWriter) ? entries.FindAll(IsKeptForWriter) : entries;
        return answering.Select(entry => entry.Member).Distinct().ToList() is [var only] ? only : null;
    }

    private static bool IsKeptForWriter(Entry entry)
    {
        return entry.Restated.CalledFrom?.Any(caller => ReferenceEquals(caller, BodyEmitter.ImplicitWriter)) == true;
    }

    public static Entry? Restated(Method method, MemberType? owner, IMistType? closing = null)
    {
        return InScope?.FirstOrDefault(entry => ReferenceEquals(entry.Receiver, owner) && ReferenceEquals(entry.Restated.Method, method)
            && (closing is null ? QualifiedCall.Restates(entry.Restated.Closing) : ContextKeys.Same(entry.Restated.Closing, closing)) && !ConstructionLowering.TracksAbstractDispatch(method));
    }

    public static Method? Synchronous(Method? member)
    {
        return member is { Modifiers.IsAsync: false } && Of(member) is not null ? member : null;
    }

    public static Entry? Of(object member)
    {
        return InScope?.FirstOrDefault(entry => ReferenceEquals(entry.Member, member));
    }

    public static IEnumerable<object> Alternatives(object member)
    {
        return Of(member) is { } stored ? InScope!.Where(entry => ReferenceEquals(entry.Restated.Method, stored.Restated.Method)).Select(entry => entry.Member) : [member];
    }

    private static bool Writes(StructType receiver, RestatedDefault restated)
    {
        using var restating = QualifiedCall.Restating(receiver, restated.Method, restated.Path);
        return AsyncReceiverWrites.Of(receiver, restated.Method.Modifiers, restated.Method.Body, followsRebinds: false);
    }

    public static bool CompletesWriter(Entry entry, IReadOnlySet<(object Member, StructType Receiver)> losses)
    {
        var discarded = BodyWalker.DescendantsAndSelf(entry.Restated.Method.Body!).OfType<ExpressionStatement>()
            .Select(statement => statement.Expression).ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
        return !entry.Member.Modifiers.IsAsync && RunsOnReceiver(entry.Receiver, entry.Restated, (call, answer) => Of(answer) is { } nested
            ? losses.Contains((nested.Restated.Method, nested.Receiver))
            : !discarded.Contains(call) && QualifiedCall.RunsPromoted(call.Method, Operands.ReceiverOf(call)));
    }

    private static bool LendsStorage(StructType receiver, RestatedDefault restated)
    {
        return RunsOnReceiver(receiver, restated, (_, _) => true);
    }

    private static bool RunsOnReceiver(StructType receiver, RestatedDefault restated, Func<InvocationExpression, Method, bool> applies)
    {
        using var restating = QualifiedCall.Restating(receiver, restated.Method, restated.Path);
        return BodyWalker.DescendantsAndSelf(restated.Method.Body!).OfType<InvocationExpression>().Any(call => QualifiedCall.RestatesOn(Operands.ReceiverOf(call))
            && QualifiedCall.StorageAnswer(call.Method, call.DefaultClosing) is { } answer && AsyncStructReceiver.AcceptsStorage(answer) && applies(call, answer));
    }

    private static Method Declared(Method method, StructType receiver)
    {
        var declared = new Method(method.Name, method.ReturnType, method.ParametersList, method.Modifiers)
        {
            DeclaringType = receiver,
            DeclarationNode = method.DeclarationNode,
            Scope = method.Scope,
            Body = method.Body,
        };
        declared.TypeParametersList.AddRange(method.TypeParametersList);
        return declared;
    }

    internal sealed record Entry(Method Member, StructType Receiver, RestatedDefault Restated)
    {
        public string Name => Restated.GeneratedName ?? (Restated.RoutedClosing ? AbstractDispatch.ClosingRestatedName(Restated.Method, Restated.Closing) : null)
            ?? AbstractDispatch.RestatedName(Restated.Method) ?? OverloadNames.Spelled(Restated.Method);

        public IDisposable Restating()
        {
            return QualifiedCall.Restating(Receiver, Restated.Method, Restated.Path, hasCell: true);
        }
    }
}