using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How a `with` mapping's forwarder reaches a source that is an abstract's default. Lookup gives such a source the
/// closing it was found at only where the conformer's own members leave the default's name ambiguous or hidden. A public
/// restatement on the base chain answers the plain name, so a class goes through the closing only where there is none.
/// A struct always has a copy of its own to name, since a cast would box it.
/// </summary>
internal static class MappedDefaultCall
{
    public static IMistType? Closing(ConcreteType owner, Method? source)
    {
        return owner is ClassType && source is { DefaultClosing: { } closing, DefaultDeclaration: { } declared } && !Restated(owner, declared, closing)
            ? QualifiedCall.ThroughSelectedDefault(owner, declared, closing) : null;
    }

    public static string Name(ConcreteType owner, Method source)
    {
        return (owner is StructType && source is { DefaultClosing: { } closing, DefaultDeclaration: { } declared }
            ? QualifiedCall.Name(owner, declared, closing) : null) ?? CopyName(owner, source) ?? OverloadNames.Spelled(source);
    }

    private static string? CopyName(ConcreteType owner, Method source)
    {
        return owner is StructType && source is { DefaultClosing: null, Body: not null, DeclaringType: AbstractType }
            && DefaultMemberDuplication.For(owner, owner.MethodsList).FindAll(entry =>
                !entry.Explicit && ReferenceEquals(entry.Method, source.SourceDeclaration ?? source)) is [var only]
            ? only.GeneratedName : null;
    }

    private static bool Restated(ConcreteType owner, Method declared, IMistType closing)
    {
        return ConformanceAnalyzer.ReceiverChain(owner).Any(link => DefaultMemberDuplication.For(link.Type, link.Type.MethodsList).Exists(entry =>
            entry is { Explicit: false, GeneratedName: null, RoutedClosing: false } && ReferenceEquals(entry.Method, declared)
            && ContextKeys.Same(link.Substitution.Apply(entry.Closing, interner: null), closing)));
    }
}