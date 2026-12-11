using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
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
/// SUPPRESSED ONLY BY THE CONFORMER'S OWN MEMBERS, matched on name and parameter count. A member
/// reached through a concrete BASE does not suppress it, so the restatement hides that base member.
/// That reads wrong and is deliberate: it is what the classic pipeline does, and it is what Mist
/// means, since conformance is the conformer's own claim and the default is the abstract's answer
/// for anyone who does not answer for themselves. <c>declared</c> is passed in rather than read off
/// the type for the same reason a duplicate member would otherwise reach C#: a struct emits a
/// FLATTENED set, so only what is actually being emitted can decide what is already answered.
/// A default of a value-routed abstract is the exception: it is restated under a name no Mist member can take
/// (see <see cref="AbstractDispatch.RestatedName"/>), so it hides nothing and nothing hides it, and it is
/// suppressed only where a member of the conformer answers its slot. Another abstract's default of the same
/// name never suppresses it, since that default does not fill its slot.
/// </para>
/// <para>
/// The walk is seeded from the type's OWN base list and proceeds breadth-first, so where two
/// abstracts default one name the nearest wins and exactly one member is emitted -- which is also
/// what keeps C# from seeing the name declared twice. Where a call on the type could not say which default it
/// takes (<see cref="AbstractDefaultCallAnalyzer"/>), because the abstract has a dependent slot and the type
/// reaches it at several closings or reaches another abstract's default of the same signature, no default is
/// restated under its own name: each is restated once per closing under a name no Mist member can take, with
/// <see cref="RestatedDefault.Closing"/> set, and answers only that closing's slot. A restated default calling
/// one of them on <c>this</c> reaches the copy for the closing it is itself written for. A default with a method
/// constraint C# refuses at its closing (<see cref="ConstraintEmitter.Refused"/>) is restated the same way, since only
/// an explicit implementation can inherit that constraint and a public member could not implement its slot.
/// </para>
/// </summary>
internal static class DefaultMemberDuplication
{
    [ThreadStatic]
    private static RestatedDefault? writing;

    public static List<RestatedDefault> For(ConcreteType type, IReadOnlyList<Method> declared)
    {
        var restated = new List<RestatedDefault>();

        foreach(var (abstractType, path, first) in Conformances(type))
        {
            foreach(var method in abstractType.MethodsList)
            {
                if(method.Body is null || (AbstractDispatch.Dispatched(method) && (ConversionClassifier.ClosingsOf(type, abstractType).DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).Count() > 1 || Filled(type, abstractType, method))))
                {
                    continue;
                }

                if(!AbstractDispatch.Dispatched(method) && (Contested(type, method) || (first && Releases(method, path))))
                {
                    var closing = ClosingOf(abstractType, path);

                    if(Defaults(type, method, closing) && !restated.Exists(entry => ReferenceEquals(entry.Method, method) && entry.Closing?.FullyQualifiedName == closing.FullyQualifiedName))
                    {
                        restated.Add(new RestatedDefault(method, path, closing));
                    }

                    continue;
                }

                if(!first)
                {
                    continue;
                }

                var written = ValuePack.Expand(method.ParametersList, TypeSubstitution.ForPath(receiver: null, path, interner: null), interner: null);

                if(AbstractDispatch.Dispatched(method)
                    || (!Claims(declared, method.Name, written.Count)
                        && !Claims(restated.FindAll(entry => entry.Closing is null && !AbstractDispatch.Dispatched(entry.Method)).ConvertAll(entry => entry.Method), method.Name, method.ParametersList.Count)))
                {
                    restated.Add(new RestatedDefault(method, path));
                }
            }
        }

        return restated;
    }

    public static string? ClosingCallName(Method? method, IMistType? held)
    {
        var member = method?.SourceDeclaration ?? method;

        if(member is not { Body: not null, Modifiers.IsStatic: false, DeclaringType: AbstractType definition } || AbstractDispatch.Dispatched(member))
        {
            return null;
        }

        foreach(var bound in AbstractDispatch.Bounds(held))
        {
            for(var type = Definition(bound) as ConcreteType; type is not null; type = Definition(type.BaseType) as ConcreteType)
            {
                var copies = For(type, Emitted(type)).FindAll(entry => entry.Closing is not null && ReferenceEquals(entry.Method, member));

                if(copies.Count == 0)
                {
                    continue;
                }

                var wanted = writing is { } current ? Reaching(current, definition)?.FullyQualifiedName : null;
                var copy = copies.Find(entry => entry.Closing!.FullyQualifiedName == wanted) ?? (copies.Count == 1 ? copies[0] : null);

                return copy is null ? null : AbstractDispatch.ClosingRestatedName(member, copy.Closing!);
            }
        }

        return null;
    }

    public static IDisposable Writing(RestatedDefault entry)
    {
        var outer = writing;
        writing = entry;
        return new WritingScope(outer);
    }

    public static bool Restates(ConcreteType type, Method member)
    {
        return For(type, Emitted(type)).Exists(entry => ReferenceEquals(entry.Method, member));
    }

    private static IReadOnlyList<Method> Emitted(ConcreteType type)
    {
        return type is StructType structure
            ? new StructFlattener(new DiagnosticBag()).Flatten(structure).Methods
            : type.MethodsList;
    }

    private static bool Filled(ConcreteType type, AbstractType abstractType, Method method)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();

        return ConversionClassifier.ClosingsOf(type, abstractType).Any(closing => ConformanceAnswers.Method(
            method, TypeSubstitution.ForReceiver(closing), fillers, mappings: null, interner: null, type)?.Member is { } answer
            && !ReferenceEquals(answer.SourceDeclaration ?? answer, method));
    }

    private static bool Contested(ConcreteType type, Method method)
    {
        return AbstractDefaultCallAnalyzer.Ambiguous(method, type).Count > 0 || AbstractDefaultCallAnalyzer.Rivals(method, type).Count > 0;
    }

    private static bool Releases(Method method, IReadOnlyList<ConstructedType> path)
    {
        var closing = TypeSubstitution.ForPath(receiver: null, path, interner: null);

        return method.TypeParametersList.Exists(parameter => parameter.ConstraintsList.OfType<TypeConstraint>().Any(
            constraint => ConstraintEmitter.Refused(constraint.ConstraintType, closing.Apply(constraint.ConstraintType, interner: null))));
    }

    private static bool Defaults(ConcreteType type, Method method, IMistType closing)
    {
        return ConformanceAnswers.Method(method, TypeSubstitution.ForReceiver(closing as ConstructedType), [.. ConformanceAnalyzer.Fillers(type)], mappings: null, interner: null, type)?.Member is not { } answer
            || ReferenceEquals(answer.SourceDeclaration ?? answer, method);
    }

    private static IMistType ClosingOf(AbstractType abstractType, IReadOnlyList<ConstructedType> path)
    {
        return abstractType.TypeParametersList.Count == 0
            ? abstractType
            : TypeSubstitution.ForPath(receiver: null, path, interner: null).Apply(new ConstructedType(abstractType, abstractType.TypeParametersList), interner: null);
    }

    private static IMistType? Reaching(RestatedDefault from, AbstractType target)
    {
        var start = (AbstractType)from.Method.DeclaringType!;
        var pending = new Queue<(AbstractType Type, IReadOnlyList<ConstructedType> Path)>([(start, from.Path)]);
        var seen = new HashSet<AbstractType>();

        while(pending.TryDequeue(out var current))
        {
            if(ReferenceEquals(current.Type, target))
            {
                return ClosingOf(target, current.Path);
            }

            if(!seen.Add(current.Type))
            {
                continue;
            }

            foreach(var inherited in current.Type.BaseAbstractTypes)
            {
                if(Definition(inherited) is AbstractType parent)
                {
                    pending.Enqueue((parent, inherited is ConstructedType constructed ? [.. current.Path, constructed] : current.Path));
                }
            }
        }

        return null;
    }

    private static IMistType? Definition(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static bool Claims(IReadOnlyList<Method> methods, string name, int parameterCount)
    {
        foreach(var candidate in methods)
        {
            if(candidate.Name == name && candidate.ParametersList.Count == parameterCount)
            {
                return true;
            }
        }

        return false;
    }

    private static List<(AbstractType Type, IReadOnlyList<ConstructedType> Path, bool First)> Conformances(ConcreteType type)
    {
        var found = new List<(AbstractType, IReadOnlyList<ConstructedType>, bool)>();
        var seen = new HashSet<AbstractType>();
        var closings = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(MistType Type, IReadOnlyList<ConstructedType> Path)>();

        foreach(var declared in type.BaseAbstractTypes)
        {
            queue.Enqueue((declared, []));
        }

        while(queue.Count > 0)
        {
            var (current, path) = queue.Dequeue();
            var constructed = current as ConstructedType;
            var definition = constructed?.Definition ?? current;
            var reached = constructed is null ? path : [.. path, constructed];

            if(definition is not AbstractType abstractType || !closings.Add(ClosingOf(abstractType, reached).FullyQualifiedName))
            {
                continue;
            }

            found.Add((abstractType, reached, seen.Add(abstractType)));

            foreach(var inherited in abstractType.BaseAbstractTypes)
            {
                queue.Enqueue((inherited, reached));
            }
        }

        return found;
    }

    private sealed class WritingScope(RestatedDefault? outer) : IDisposable
    {
        public void Dispose()
        {
            writing = outer;
        }
    }
}

/// <summary>
/// A default restated into a conformer, with the constructed abstracts it was reached through --
/// the substitution its signature and body are spelled under, since the abstract's own parameters
/// are not in scope in the conformer and its arguments are.
/// </summary>
internal sealed record RestatedDefault(Method Method, IReadOnlyList<ConstructedType> Path, IMistType? Closing = null);