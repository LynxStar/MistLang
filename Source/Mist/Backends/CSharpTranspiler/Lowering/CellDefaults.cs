using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The async defaults a struct restates over a caller's cell. The body shares the caller's storage across its awaits, as a
/// copy handed back at the end could not: a write the caller makes meanwhile would be lost. A default whose restated body
/// would mean something else (<see cref="ReceiverDefaults"/>) is left to the interface, which runs it on a boxed copy.
/// </summary>
internal static class CellDefaults
{
    public static List<RestatedDefault> For(StructType type)
    {
        if(type.IsRef || type.IsReadonly)
        {
            return [];
        }

        var reached = AbstractInheritance.ReachedWithPath(AbsorbedAbstracts.WithWithheld(type).Concat(AbsorbedAbstracts.Conformed(type)), interner: null).ToList();
        if(!reached.Exists(each => each.Definition.MethodsList.Exists(method => IsRoot(type, method))))
        {
            return [];
        }

        var candidates = new List<RestatedDefault>();
        foreach(var (closing, definition, _, path) in reached.DistinctBy(each => each.Type.FullyQualifiedName, StringComparer.Ordinal))
        {
            foreach(var method in definition.MethodsList.Where(method => IsAsyncDefault(method) && RunsDefault(type, closing, method)))
            {
                candidates.Add(new RestatedDefault(method, path, closing,
                    GeneratedName: IdentifierSpelling.Generated("__mistDefault", $"Cell{candidates.Count}"), OnCell: true));
            }
        }

        var kept = new HashSet<RestatedDefault>(ReferenceEqualityComparer.Instance);
        foreach(var root in candidates.Where(entry => IsRoot(type, entry.Method)))
        {
            var called = new HashSet<RestatedDefault>(ReferenceEqualityComparer.Instance);
            if(KeepsMeaning(type, root, candidates, called))
            {
                kept.UnionWith(called);
            }
        }

        return candidates.FindAll(kept.Contains);
    }

    public static RestatedDefault? Find(StructType type, IMistType closing, Method slot)
    {
        return For(type).Find(entry => ReferenceEquals(entry.Method, slot) && ContextKeys.Same(entry.Closing, closing));
    }

    public static string? Called(InvocationExpression call)
    {
        return call.DefaultClosing is null && QualifiedCall.OnSelf(Operands.ReceiverOf(call)) && (call.Method?.SourceDeclaration ?? call.Method) is { } slot && IsAsyncDefault(slot)
            && ReceiverSpelling.CellOwner is { } owner && PurityJudge.DefinitionOf(owner) is StructType type
            && DefaultMemberDuplication.ReachedByWritten((AbstractType)slot.DeclaringType!) is { } closing
            ? Find(type, closing, slot)?.GeneratedName : null;
    }

    private static bool IsAsyncDefault(Method method)
    {
        return method.Body is not null && ReferenceEquals(AsyncSlotReceiver.Slot(method), method);
    }

    private static bool IsRoot(StructType type, Method method)
    {
        return AsyncReceiverSignatures.Writes(method, type) && IsAsyncDefault(method);
    }

    private static bool KeepsMeaning(StructType type, RestatedDefault entry, List<RestatedDefault> candidates, HashSet<RestatedDefault> visited)
    {
        return !visited.Add(entry) || ReceiverDefaults.RunOnCell(type, entry.Method, entry.Closing, called =>
        {
            var closing = ConformanceAnalyzer.ReachedTypes([entry.Closing], interner: null, type).FirstOrDefault(each => ReferenceEquals(each.Abstract, called.DeclaringType)).Type;
            if(closing is null || AsyncReceiverSignatures.LosesWrites(called, type))
            {
                return false;
            }

            if(!RunsDefault(type, closing, called))
            {
                return true;
            }

            return AsyncPromotion.EmitsAsync(called)
                ? candidates.Find(each => ReferenceEquals(each.Method, called) && ContextKeys.Same(each.Closing, closing)) is { } next && KeepsMeaning(type, next, candidates, visited)
                : ReceiverDefaults.RunOn(type, called, entry.Closing) ? QualifiedCall.Restates(type, called, closing) : called.Modifiers.IsReadonly || !ReceiverDefaults.Reaches(called);
        });
    }

    private static bool RunsDefault(StructType type, IMistType closing, Method slot)
    {
        var substitution = ConformanceAnalyzer.ReachedTypes([closing], interner: null, type).First(each => ReferenceEquals(each.Abstract, slot.DeclaringType)).Substitution;
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        return ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot, substitution, fillers, mappings: null, AsyncPromotion.Interner, closing: closing, conformer: type) is null or { Member.DeclaringType: AbstractType }
            && QualifiedAnswers.At(EmissionFlow.Graphs.Clones, type, closing, slot) is null or { Member: Method { DeclaringType: AbstractType } };
    }
}