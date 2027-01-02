using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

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
    private readonly DependentSlots slots = new(new SlotFacts(interner), written);

    public SlotInference(TypeInterner interner)
        : this(interner, [])
    {
    }

    public IMistType? Unknown(IOverload candidate, TypeParameter parameter, Expression argument, ConstructedType closing, int ordinal)
    {
        return ((SlotCapture?)slots.Capture(candidate, parameter, new SlotArgument(argument, interner), closing, ordinal))?.Value;
    }

    public void Nested(IOverload candidate, TypeParameter parameter, IMistType argument)
    {
        slots.Nested(candidate, parameter, argument);
    }

    public IReadOnlyList<SlotCapture> CapturesOf(IOverload candidate)
    {
        return [.. slots.CapturesOf(candidate).Cast<SlotCapture>()];
    }

    public (TypeParameter Parameter, IMistType Type)? RefusedFor(IOverload candidate)
    {
        return slots.RefusedFor(candidate) is { } refusal ? ((TypeParameter)refusal.Parameter, refusal.Shown) : null;
    }

    internal bool RefuseCall(OverloadChoice<Method> choice, Expression? receiver, SyntaxNode node, BuilderContext context)
    {
        var use = choice.Selected is { } selected ? new SlotUse(selected, choice.Substitution, receiver, interner) : null;
        return Report(slots.Refuse(use, choice.Uninferred), node, context);
    }

    internal static bool RefuseUncarried(SlotUse use, bool readsArguments, SyntaxNode node, BuilderContext context)
    {
        return Report(SlotCarriers.FirstUncarried(use, readsArguments, new SlotFacts(context.ProgramModel.TypeInterner)), node, context);
    }

    private static bool Report(SlotRefusal? refusal, SyntaxNode node, BuilderContext context)
    {
        if(refusal is null)
        {
            return false;
        }

        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.SlotNotInferable,
            node, null, new NameValue(refusal.Parameter.Name), DiagnosticSnapshot.Type(refusal.Shown));
        return true;
    }
}