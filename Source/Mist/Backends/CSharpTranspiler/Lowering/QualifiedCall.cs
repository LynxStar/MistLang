using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A qualified member is emitted twice over: its body as a public member under a generated `__` name,
/// and the C# explicit implementation of its closing as a forwarder to it. A call on the type that only
/// that member answers (explicit-closing-implementations Requirement 7.3) names the public member rather
/// than casting to the closing, which would box a struct and lose what the member writes to it. While a default
/// is restated on a type (<see cref="Restating"/>), a call on <c>this</c> in its body of a slot of an abstract the
/// type splits (<see cref="QualifiedAnswers.Splits"/>) would be ambiguous on the type, so it goes to the closing
/// that default reaches instead: to the qualified member's or the `with` mapping's member by name, or else through
/// a cast to that closing (<see cref="Through"/>), so C# dispatches it there.
/// </summary>
internal static class QualifiedCall
{
    [ThreadStatic]
    private static (ConcreteType Type, IMistType Through)? restating;

    public static IDisposable Restating(ConcreteType type, Method method, IReadOnlyList<ConstructedType> path)
    {
        var previous = restating;
        var through = path.Count > 0 && ReferenceEquals(path[^1].Definition, method.DeclaringType) ? (IMistType)path[^1] : method.DeclaringType!;
        restating = (type, TypeSubstitution.ForPath(receiver: null, path, interner: null).Apply(through, interner: null));
        return new Scope(() => restating = previous);
    }

    public static IMistType Receiver(MemberAccessExpression access)
    {
        return access.Receiver is ThisExpression && restating is { } scope ? scope.Type : access.Receiver.Type;
    }

    public static string? Name(IMistType? receiver, object? selected, IMistType? selectedClosing = null, ConcreteType? writer = null)
    {
        if(selectedClosing is not null)
        {
            return SelectedQualified(receiver, selected, selectedClosing, writer)
                ?? StructRestatement(receiver, selected, selectedClosing)?.GeneratedName
                ?? UnknownClosingRelays.Name(receiver, selected, selectedClosing);
        }

        if(Within(receiver, selected) is { } within)
        {
            return within switch
            {
                { Qualified: true } => HiddenName(within.Member),
                { Member: Method { DeclaringType: not AbstractType } mapped } => mapped.Name,
                { Member: Property { DeclaringType: not AbstractType } mapped } => mapped.Name,
                _ => StructRestatement(receiver, within.Member, within.Closing)?.GeneratedName,
            };
        }

        if(ReachedClosing(receiver, selected) is { } reached && QualifiedAnswers.YieldsToPlainMember(restating!.Value.Type, reached, selected!))
        {
            return null;
        }

        return receiver is not null && QualifiedAnswers.Call(receiver, selected, writer: writer) is [var only]
            ? only switch
            {
                { Qualified: true } => HiddenName(only.Member),
                { Member: Method { DeclaringType: StructType } mapped } when IsDerivedStruct(receiver) => Written(receiver, writer, selected) ?? OverloadNames.Spelled(mapped),
                { Member: Property { DeclaringType: StructType } mapped } when IsDerivedStruct(receiver) => Written(receiver, writer, selected) ?? mapped.Name,
                _ => null,
            }
            : null;
    }

    private static string? Written(IMistType receiver, ConcreteType? writer, object? selected)
    {
        return writer is null || ReferenceEquals(Definition(receiver), writer) ? null : Name(writer, selected);
    }

    private static bool IsDerivedStruct(IMistType receiver)
    {
        return Definition(receiver) is StructType { BaseType: not null };
    }

    private static IMistType Definition(IMistType receiver)
    {
        var concrete = DefaultSlots.ConcreteReceiver(receiver);
        return (concrete as ConstructedType)?.Definition ?? concrete;
    }

    public static IMistType? Through(IMistType? receiver, Method? selected)
    {
        return Within(receiver, selected, throughDefault: true) is { Qualified: false, Member: Method { DeclaringType: AbstractType } } within
            && restating is { } scope
            && (scope.Type is not StructType || DefaultMemberDuplication.ClosingCallName(selected, receiver) is null)
            && StructRestatement(receiver, within.Member, within.Closing) is not { NeedsAsyncStorage: false }
            ? SlotLift.Base(within.Closing, scope.Type) ?? within.Closing : null;
    }

    public static IMistType? ThroughSelectedDefault(IMistType? receiver, Method? method, IMistType? closing, ConcreteType? writer = null)
    {
        if(closing is null || receiver is null)
        {
            return closing;
        }

        return SelectedQualified(receiver, method, closing, writer) is not null || UsesStructRestatement(receiver, method, closing)
            || UnknownClosingRelays.Name(receiver, method, closing) is not null
            ? null : closing;
    }

    private static bool UsesStructRestatement(IMistType? receiver, Method? method, IMistType closing)
    {
        var restatement = StructRestatement(receiver, method, closing);
        if(restatement is { NeedsAsyncStorage: true })
        {
            EmissionDiagnostics.RefuseStructDefault(restatement.Method);
            return false;
        }

        return restatement is not null;
    }

    private static RestatedDefault? StructRestatement(IMistType? receiver, object? selected, IMistType closing)
    {
        if(receiver is null || selected is not Method method)
        {
            return null;
        }

        var concrete = DefaultSlots.ConcreteReceiver(receiver);
        var construction = concrete as ConstructedType;
        if((construction?.Definition ?? concrete) is not StructType structure)
        {
            return null;
        }

        var substitution = TypeSubstitution.ForReceiver(construction);
        return DefaultMemberDuplication.For(structure, structure.MethodsList).Find(entry =>
            ReferenceEquals(entry.Method, method) && ContextKeys.Same(substitution.Apply(entry.Closing, interner: null), closing));
    }

    private static string? SelectedQualified(IMistType? receiver, object? selected, IMistType closing, ConcreteType? writer)
    {
        return receiver is not null && selected is not null
            && QualifiedAnswers.At(DefaultSlots.ConcreteReceiver(receiver), closing, selected, writer) is { Qualified: true } answer
            ? HiddenName(answer.Member) : null;
    }

    private static QualifiedAnswers.ClosingAnswer? Within(IMistType? receiver, object? selected, bool throughDefault = false)
    {
        return ReachedClosing(receiver, selected, throughDefault) is { } closing ? QualifiedAnswers.At(restating!.Value.Type, closing, selected!) : null;
    }

    private static IMistType? ReachedClosing(IMistType? receiver, object? selected, bool throughDefault = false)
    {
        var start = receiver is null ? null : OptionalUnion.InnerType(receiver) ?? receiver;

        if(restating is not { } scope || start is null || !ReferenceEquals(start is ConstructedType constructed ? constructed.Definition : start, scope.Type)
            || QualifiedAnswers.SlotOwner(selected) is not { } abstractType)
        {
            return null;
        }

        // A subclass can reimplement this closing after the restated body is emitted.
        var dispatchesDefault = throughDefault && scope.Type is ClassType && selected is Method method
            && (method.SourceDeclaration ?? method).Body is not null;

        if(!dispatchesDefault && !QualifiedAnswers.Splits(scope.Type, abstractType) && DefaultSlots.CompetingClosings(start, selected).Count < 2)
        {
            return null;
        }

        return ConformanceAnalyzer.ReachedTypes([scope.Through], interner: null, scope.Type).FirstOrDefault(each => ReferenceEquals(each.Abstract, abstractType)).Type;
    }

    public static bool IsHidden(string name, Method method)
    {
        return name.StartsWith($"__{method.Name}_", StringComparison.Ordinal);
    }

    public static string HiddenName(object member)
    {
        var (name, owner, index) = member switch
        {
            Method method => (method.Name, method.DeclaringType, method.DeclaringType?.MethodsList.FindAll(each => each.ImplementedClosing is not null).IndexOf(method) ?? 0),
            Property property => (property.Name, property.DeclaringType, property.DeclaringType?.PropertiesList.FindAll(each => each.ImplementedClosing is not null).IndexOf(property) ?? 0),
            _ => throw new ArgumentException("A qualified member is a method or a property.", nameof(member)),
        };

        return $"__{name}_{MistType.StripArity(owner?.Name ?? "")}{index}";
    }

    private sealed class Scope(Action restore) : IDisposable
    {
        public void Dispose()
        {
            restore();
        }
    }
}