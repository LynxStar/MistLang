using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The closing a member reached through a value is substituted with (runtime-dependent-values Requirement
/// 7.6). A slot the receiver's type closes with a capture or a refinement stands for what is provable about
/// the receiver's value, not for the value itself, so the member's signature reads the receiver's own slot
/// instead: a capture whose initializer is that read, owned by the node that reaches the member, which an
/// argument or a write meets by equality, for a method, a field, a property or an indexer. Only a receiver that
/// is a plain read is given one, since the capture reads the receiver again; through any other receiver the
/// member keeps the type's closing, and Stage 5 meets those slots through the receiver as evaluated. A receiver
/// typed by a type parameter reaches the member through one of its constraints, the head of the member's path,
/// so that closing is the one given the receiver's own slots.
/// </summary>
internal static class ReceiverSlots
{
    public static (ConstructedType? Closing, IReadOnlyList<SlotCapture> Captures) Own(Expression receiver, ConstructedType? closing, TypeInterner interner)
    {
        if(closing is not { Definition: ClassType or StructType or AbstractType } || closing.Definition is not IHasTypeParameters declared || !Readable(receiver))
        {
            return (closing, []);
        }

        var arguments = closing.TypeArguments.ToArray();
        var captures = new List<SlotCapture>();

        foreach(var parameter in declared.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false } && parameter.Ordinal < arguments.Length))
        {
            if(arguments[parameter.Ordinal] is not (CapturedValue or RefinementArgument) || InstanceSlotRead.Contract(parameter) is not { } contract)
            {
                continue;
            }

            var read = new MemberAccessExpression(receiver.Node, receiver, parameter.Name, contract, member: new TypeResult(parameter, Constrained(receiver) ? [closing] : null));

            if(SlotValueBinder.Capture(read, parameter, $"{Named(receiver)}.{parameter.Name}", interner, converted: true) is { } capture)
            {
                arguments[parameter.Ordinal] = capture.Value;
                captures.Add(capture);
            }
        }

        return captures.Count == 0 ? (closing, []) : (interner.GetOrCreateConstructedType(closing.Definition, arguments, closing.Enclosing), captures);
    }

    public static (IReadOnlyList<ConstructedType> Path, IReadOnlyList<SlotCapture> Captures) Own(Expression receiver, IReadOnlyList<ConstructedType> path, TypeInterner interner)
    {
        return Constrained(receiver) && path.Count > 0 && Own(receiver, path[0], interner) is ({ } owned, { Count: > 0 } captures)
            ? ([owned, .. path.Skip(1)], captures)
            : (path, []);
    }

    public static (IReadOnlyDictionary<Method, IReadOnlyList<ConstructedType>>? Paths, IReadOnlyList<SlotCapture> Captures) Own(
        Expression receiver, IReadOnlyDictionary<Method, IReadOnlyList<ConstructedType>>? paths, TypeInterner interner)
    {
        if(paths is null || !Constrained(receiver))
        {
            return (paths, []);
        }

        var heads = new Dictionary<ConstructedType, (ConstructedType? Closing, IReadOnlyList<SlotCapture> Captures)>(ReferenceEqualityComparer.Instance);
        var owned = new Dictionary<Method, IReadOnlyList<ConstructedType>>(ReferenceEqualityComparer.Instance);

        foreach(var (method, path) in paths)
        {
            if(path.Count > 0 && !heads.ContainsKey(path[0]))
            {
                heads[path[0]] = Own(receiver, path[0], interner);
            }

            owned[method] = path.Count > 0 && heads[path[0]] is ({ } closing, { Count: > 0 }) ? [closing, .. path.Skip(1)] : path;
        }

        var captures = heads.Values.SelectMany(made => made.Captures).ToList();

        return captures.Count == 0 ? (paths, []) : (owned, captures);
    }

    public static (ConstructedType? Closing, IReadOnlyList<SlotCapture> Captures) Own(
        Expression receiver, Indexer indexer, TypeInterner interner, IReadOnlyList<ConstructedType>? path = null)
    {
        return Constrained(receiver) && SlotReads.Holdings(receiver.Type).Where(closing => Indexability.Indexers(closing).Contains(indexer))
                .OrderByDescending(closing => path is [var head, ..] && ReferenceEquals(closing, head)).FirstOrDefault() is { } holding
            ? Own(receiver, holding, interner)
            : (null, []);
    }

    private static bool Constrained(Expression receiver)
    {
        return ConversionRelation.Unrefined(receiver.Type) is TypeParameter && Readable(receiver);
    }

    public static IReadOnlyList<SlotCapture> Used(IReadOnlyList<SlotCapture> captures, IEnumerable<IMistType> types)
    {
        if(captures.Count == 0)
        {
            return captures;
        }

        var mentioned = types.ToList();

        return [.. captures.Where(capture => mentioned.Exists(type => CaptureScope.Mentions(type, capture)))];
    }

    private static string Named(Expression receiver)
    {
        return receiver is MemberAccessExpression { Receiver: not ThisExpression } access
            ? $"{Named(access.Receiver)}.{access.MemberName}"
            : SlotValueBinder.Written(receiver.Node, "receiver");
    }

    private static bool Readable(Expression receiver)
    {
        return receiver switch
        {
            LocalReferenceExpression or FieldReferenceExpression or PropertyReferenceExpression => true,
            MemberAccessExpression { Member: FieldResult, Receiver: var inner } => inner is ThisExpression || Readable(inner),
            _ => false,
        };
    }
}