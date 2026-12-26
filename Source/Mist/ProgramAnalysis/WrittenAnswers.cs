using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The member a use of an abstract's slot by name on <c>this</c> runs in a body a struct wrote, whichever struct the body
/// runs on. Struct inheritance has static dispatch and overrides nothing (struct-inheritance, introduction), so a body a
/// derived struct inherits keeps the answer its writer has: a member or a qualified member of a nearer struct answers that
/// struct's own bodies only. A <c>with</c> mapping answers its closing and never a name, so the writer's own mapping
/// leaves the default to such a use as well. Stage 5 and the emitter both ask here. A default is copied into each struct
/// that takes it, so a use inside a default has no writer and is answered as the struct it runs on answers the closing.
/// </summary>
internal static class WrittenAnswers
{
    public static IMistType Seen(IMistType receiver, ConcreteType? writer)
    {
        return writer is null ? receiver
            : ConformanceAnalyzer.ReceiverChain(receiver).FirstOrDefault(link => ReferenceEquals(link.Type, writer)).Reached ?? receiver;
    }

    public static QualifiedAnswers.ClosingAnswer? At(IMistType receiver, ConcreteType? writer, IMistType closing, object slot)
    {
        var seen = Seen(receiver, writer);
        var reached = QualifiedAnswers.Reached(seen).FirstOrDefault(each => ContextKeys.Same(each.Closing, closing));
        if(reached.Closing is null)
        {
            return null;
        }

        var found = slot is Indexer ? null : QualifiedAnswers.At(seen, reached.Closing, slot);
        if(found is { Qualified: true } || (writer is null && found is { Mapping: not null }))
        {
            return found;
        }

        if(found is { Mapping: not null })
        {
            found = slot is Method { } named && (named.SourceDeclaration ?? named) is { Body: not null } kept
                ? new QualifiedAnswers.ClosingAnswer(reached.Closing, kept, Qualified: false) : null;
        }

        var fillers = ConformanceAnalyzer.Fillers(seen).ToList();
        object? own = slot switch
        {
            Method method => ConformanceAnswers.Method(method.SourceDeclaration ?? method, reached.Substitution, fillers, mappings: null, interner: null, seen)?.Member,
            Property property => ConformanceAnswers.Property(property, reached.Substitution, fillers, mappings: null, interner: null)?.Member,
            Indexer indexer => ConformanceAnswers.Indexer(indexer, reached.Substitution, fillers, interner: null),
            _ => null,
        };

        return own is null || ReferenceEquals((own as Method)?.SourceDeclaration ?? own, (slot as Method)?.SourceDeclaration ?? slot)
            ? found
            : new QualifiedAnswers.ClosingAnswer(reached.Closing, own, Qualified: false);
    }

    public static bool IsDefault(IMistType receiver, ConcreteType? writer, IMistType closing, Method slot)
    {
        return At(receiver, writer, closing, slot) is { Mapping: null, Qualified: false, Member: Method { DeclaringType: AbstractType } };
    }
}