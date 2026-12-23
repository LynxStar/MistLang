using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The async defaults a struct restates that write it through a member a <c>with</c> block maps. C# runs such a method on a
/// copy, so each one also has a form that takes the struct's storage, and a call that has storage to lend uses that form
/// (<see cref="AsyncStructReceiver.HasStorageForm"/>). <see cref="Entry.Member"/> stands for that form, declared on the struct.
/// </summary>
internal static class StoredAsyncDefaults
{
    [field: ThreadStatic]
    public static IReadOnlyList<Entry>? InScope { get; internal set; }

    public static IReadOnlyList<Entry> Of(IEnumerable<StructType> receivers)
    {
        return [.. receivers.Where(receiver => receiver is { IsRef: false, IsReadonly: false })
            .SelectMany(receiver => DefaultMemberDuplication.For(receiver, receiver.MethodsList), (receiver, restated) => (receiver, restated))
            .Where(each => each.restated is { Explicit: false, NeedsAsyncStorage: false, Method.Modifiers.IsAsync: true }
                && !AsyncStructReceiver.RequiresLocation(each.restated.Method, each.receiver) && Writes(each.receiver, each.restated))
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
            && !ConstructionLowering.TracksAbstractDispatch(entry.Restated.Method)).Select(entry => entry.Member).Distinct().ToList();
        return entries is [var only] ? only : null;
    }

    public static Entry? Restated(Method method, MemberType? owner, IMistType? closing = null)
    {
        return InScope?.FirstOrDefault(entry => ReferenceEquals(entry.Receiver, owner) && ReferenceEquals(entry.Restated.Method, method)
            && (closing is null ? QualifiedCall.Restates(entry.Restated.Closing) : ContextKeys.Same(entry.Restated.Closing, closing)) && !ConstructionLowering.TracksAbstractDispatch(method));
    }

    public static Entry? Of(object member)
    {
        return InScope?.FirstOrDefault(entry => ReferenceEquals(entry.Member, member));
    }

    /// <summary>A struct's body is emitted again in each struct that derives from it, where the call runs that struct's own form.</summary>
    public static IEnumerable<object> Alternatives(object member)
    {
        return Of(member) is { } stored ? InScope!.Where(entry => ReferenceEquals(entry.Restated.Method, stored.Restated.Method)).Select(entry => entry.Member) : [member];
    }

    private static bool Writes(StructType receiver, RestatedDefault restated)
    {
        using var restating = QualifiedCall.Restating(receiver, restated.Method, restated.Path);
        return AsyncReceiverWrites.Of(receiver, restated.Method.Modifiers, restated.Method.Body, followsRebinds: false);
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