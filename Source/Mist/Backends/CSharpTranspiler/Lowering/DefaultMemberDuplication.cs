using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The defaults a conformer has to restate as its own members, so a default is callable on a
/// concrete receiver and not only through an abstract-typed one.
/// <para>
/// RESTATED RATHER THAN FORWARDED, which is forced rather than chosen. A stub reading
/// <c>((IShape)this).Summary()</c> would not terminate: the public method it sits in IS the implicit
/// implementation of <c>IShape.Summary</c>, so the cast dispatches straight back into it. Nothing
/// else in C# reaches an interface's default body from outside the interface, so the body is emitted
/// twice -- which is also what Mist means, a default being monomorphized into each conformer the way
/// Rust does it rather than inherited.
/// </para>
/// <para>
/// A public restatement exposes one default on the concrete type. When the type reaches competing
/// defaults, interface dispatch ordinarily uses each interface body directly. A public restatement
/// inherited from a base class would implicitly implement a newly listed C# interface, so that
/// closing needs an explicit body to protect its own default.
/// </para>
/// </summary>
internal static class DefaultMemberDuplication
{
    public static List<RestatedDefault> For(ConcreteType type, IReadOnlyList<Method> declared)
    {
        return Select(type, declared, includeExplicit: type is ClassType);
    }

    private static List<RestatedDefault> Select(ConcreteType type, IReadOnlyList<Method> declared, bool includeExplicit)
    {
        var restated = new List<RestatedDefault>();
        var splitDefaultIndex = 0;
        List<(RestatedDefault Default, TypeSubstitution Substitution)>? inherited = null;
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var inheritedMethods = type is ClassType
            ? fillers.Where(filler => filler.Method is { ImplementedClosing: null } method && !ReferenceEquals(method.DeclaringType, type)).ToList()
            : [];
        var seen = new List<IMistType>();
        var reached = AbstractInheritance.ReachedWithPath(type.BaseAbstractTypes, interner: null)
            .Select(entry => (entry, ThroughWith: false));
        var mappings = type.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<MethodMapping>().ToList();

        if(includeExplicit)
        {
            reached = reached.Concat(AbstractInheritance.ReachedWithPath(
                type.ConformancesList.Select(conformance => conformance.AbstractType), interner: null)
                .Select(entry => (entry, ThroughWith: true)));
        }

        foreach(var ((closing, abstractType, substitution, path), throughWith) in reached)
        {
            if(seen.Exists(other => ContextKeys.Same(other, closing)))
            {
                continue;
            }

            seen.Add(closing);
            var split = QualifiedAnswers.Splits(type, abstractType);

            foreach(var method in abstractType.MethodsList)
            {
                if(method is not { Body: not null, Modifiers.IsStatic: false }
                    || ConformanceAnswers.Method(method, substitution, fillers, mappings: null, interner: null) is not null
                    || QualifiedAnswers.Method(type, closing, method, substitution, interner: null) is not null
                    || mappings.Exists(mapping => mapping.TargetName == method.Name && ContextKeys.Same(mapping.Declarer, closing)
                        && SlotSignatures.Answers(method, mapping.Target, substitution, TypeSubstitution.Empty, interner: null)))
                {
                    continue;
                }

                // The generated name preserves each interface's own dispatch and keeps direct struct calls unboxed.
                if(type is StructType && split)
                {
                    var needsStorage = method.Modifiers.IsAsync && AsyncStructReceiver.RequiresLocation(method, type);
                    // Mist identifiers are ASCII, so the C# letter keeps the helper out of the source namespace.
                    var name = needsStorage ? null : $"__mistDefault\u03bb{splitDefaultIndex++}";
                    restated.Add(new RestatedDefault(method, path, closing, GeneratedName: name, NeedsAsyncStorage: needsStorage));
                    continue;
                }

                // A cast to the closing would box a struct and lose mutations of its receiver.
                var selectedClosing = type is StructType ? closing : null;
                if(throughWith || split || DefaultSlots.CompetingClosings(type, method, selectedClosing).Count > 1)
                {
                    if(includeExplicit)
                    {
                        inherited ??= InheritedDefaults(type);

                        if(inherited.Exists(each => !ContextKeys.Same(each.Substitution.Apply(each.Default.Closing, interner: null), closing)
                            && each.Default.Method.Name == method.Name
                            && SlotSignatures.Answers(method, each.Default.Method, substitution, each.Substitution, interner: null)))
                        {
                            restated.Add(new RestatedDefault(method, path, closing, Explicit: true));
                        }
                    }

                    continue;
                }

                if(!ClaimsRestatement(type, method, substitution, declared, restated)
                    && !inheritedMethods.Exists(filler => InterfaceHiding.SameMethodSignature(method, substitution, filler.Method!, filler.Substitution)
                        && ConformanceAnswers.FillsSlot(type, filler.Method!, fillers)))
                {
                    restated.Add(new RestatedDefault(method, path, closing));
                }
            }
        }

        return restated;
    }

    private static bool ClaimsRestatement(
        ConcreteType type, Method method, TypeSubstitution substitution, IReadOnlyList<Method> declared, List<RestatedDefault> restated)
    {
        var publicDefaults = restated.Where(entry => !entry.Explicit && !entry.NeedsAsyncStorage && entry.GeneratedName is null);
        if(type is StructType)
        {
            return declared.Any(candidate => candidate.ImplementedClosing is null
                    && InterfaceHiding.SameMethodSignature(method, substitution, candidate, TypeSubstitution.Empty))
                || publicDefaults.Any(entry => InterfaceHiding.SameMethodSignature(
                    method, substitution, entry.Method, TypeSubstitution.ForPath(null, entry.Path, interner: null)));
        }

        var written = ValuePack.Expand(method.ParametersList, substitution, interner: null);
        return Claims(declared, method.Name, written.Count)
            || Claims(publicDefaults.Select(entry => entry.Method), method.Name, method.ParametersList.Count);
    }

    private static bool Claims(IEnumerable<Method> methods, string name, int parameterCount)
    {
        foreach(var candidate in methods)
        {
            if(candidate.ImplementedClosing is null && candidate.Name == name && candidate.ParametersList.Count == parameterCount)
            {
                return true;
            }
        }

        return false;
    }

    private static List<(RestatedDefault, TypeSubstitution)> InheritedDefaults(ConcreteType type)
    {
        return ConformanceAnalyzer.ReceiverChain(type).Skip(1).SelectMany(link =>
            Select(link.Type, link.Type.MethodsList, includeExplicit: false).Select(entry =>
                (entry, link.Substitution.ThroughPath(entry.Path, interner: null)))).ToList();
    }
}

/// <summary>
/// A default restated into a conformer, with the constructed abstracts it was reached through --
/// the substitution its signature and body are spelled under, since the abstract's own parameters
/// are not in scope in the conformer and its arguments are.
/// </summary>
internal sealed record RestatedDefault(
    Method Method, IReadOnlyList<ConstructedType> Path, IMistType Closing,
    bool Explicit = false, string? GeneratedName = null, bool NeedsAsyncStorage = false);