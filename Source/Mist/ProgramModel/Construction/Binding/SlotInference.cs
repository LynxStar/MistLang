using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ISlotInference
{
    IMistType? Unknown(IOverload candidate, TypeParameter parameter, Expression argument, ConstructedType closing, int ordinal);

    void Nested(IOverload candidate, TypeParameter parameter, IMistType argument);
}

/// <summary>
/// What a method's dependent parameter binds from an argument whose type leaves the slot <c>unknown</c>
/// (runtime-dependent-values Requirements 8.3 and 11.8). The slot has a value the object carries, so the
/// parameter binds a capture on the invocation whose initializer reads it: <c>Len(a)</c> over an
/// <c>int[]</c> binds <c>a.Length</c>, a read typed by the slot's contract as the capture it initializes
/// is. Through an abstract the read is the slot of the one closing the value holds. A slot nested in
/// another type's argument has no one value and is refused. Kept per candidate, since inference runs for each and only
/// the selected one's captures are owned. The capture is named from the argument as written, which a
/// bound postfix argument no longer spans: its node is the last suffix.
/// </summary>
internal sealed class SlotInference(TypeInterner interner, IReadOnlyList<ExpressionNode> written) : ISlotInference
{
    private readonly Dictionary<IOverload, List<SlotCapture>> captures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IOverload, (TypeParameter Parameter, IMistType Type)> refused = new(ReferenceEqualityComparer.Instance);

    public SlotInference(TypeInterner interner)
        : this(interner, [])
    {
    }

    public IMistType? Unknown(IOverload candidate, TypeParameter parameter, Expression argument, ConstructedType closing, int ordinal)
    {
        if(closing.Definition is not IHasTypeParameters declaring
            || declaring.TypeParametersList.Find(slot => slot.Ordinal == ordinal) is not { IsDependent: true } slot
            || slot.Ordinal >= closing.TypeArguments.Count
            || InstanceSlotRead.Contract(slot) is not { } type)
        {
            return null;
        }

        var held = Ancestry.Unwrap(argument.Type);
        var path = ((held as ConstructedType)?.Definition ?? held) is MistType own && closing.Definition is MemberType ancestor && !ReferenceEquals(own, ancestor)
            ? Ancestry.PathTo(own, ancestor)
            : null;
        var read = new MemberAccessExpression(argument.Node, argument, slot.Name, type, member: new TypeResult(slot, path));
        var spelled = $"{SlotValueBinder.Written(Spanning(argument), "argument")}.{slot.Name}";

        if(SlotValueBinder.Capture(read, parameter, spelled, interner) is not { } capture)
        {
            return null;
        }

        if(!captures.TryGetValue(candidate, out var owned))
        {
            owned = [];
            captures[candidate] = owned;
        }

        owned.Add(capture);
        return capture.Value;
    }

    public void Nested(IOverload candidate, TypeParameter parameter, IMistType argument)
    {
        _ = refused.TryAdd(candidate, (parameter, Unknowing(argument)));
    }

    public IReadOnlyList<SlotCapture> CapturesOf(IOverload candidate)
    {
        return captures.TryGetValue(candidate, out var owned) ? owned : [];
    }

    public (TypeParameter Parameter, IMistType Type)? RefusedFor(IOverload candidate)
    {
        return refused.TryGetValue(candidate, out var failure) ? failure : null;
    }

    private IMistType Unknowing(IMistType type)
    {
        return type switch
        {
            UnknownValueType => UnknownType.Instance,
            ConstructedType constructed => interner.GetOrCreateConstructedType(
                constructed.Definition, [.. constructed.TypeArguments.Select(Unknowing)],
                constructed.Enclosing is { } enclosing ? Unknowing(enclosing) as ConstructedType : null),
            FunctionType function => interner.GetOrCreateFunctionType([.. function.ParameterTypes.Select(Unknowing)], Unknowing(function.ReturnType), function.IsPure),
            _ => type,
        };
    }

    private Storm.Runtime.SyntaxNode Spanning(Expression argument)
    {
        var span = argument.Node.Span;

        return written.FirstOrDefault(node => node.Span.Start <= span.Start && span.End <= node.Span.End) ?? argument.Node;
    }
}