using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed record SpecializationUse(
    IHasTypeParameters Declaration, IReadOnlyList<IMistType> Arguments, TypeParameter Parameter, IMistType Argument)
{
    public void Report(ProgramModelClass model, DiagnosticBag diagnostics, MistDiagnostic descriptor, params ReadOnlySpan<SlotValue> details)
    {
        var (symbol, name, fallback) = Declaration switch
        {
            ExtensionGetter getter => (DiagnosticSnapshot.Symbol(getter, getter.Property.Name), getter.Property.Name, getter.DeclarationNode),
            Method method => (DiagnosticSnapshot.Symbol(method, method.Name), method.Name, method.DeclarationNode),
            MemberType type => (BackendFacts.Symbol(type, "", MistType.StripArity(type.Name)), MistType.StripArity(type.Name), type.DeclarationNode),
            _ => throw new InvalidOperationException(),
        };
        var node = model.ConstructorConstraintClosures.Closings
            .Where(closing => ReferenceEquals(closing.Parameter, Parameter) && ReferenceEquals(closing.Argument, Argument))
            .MaxBy(closing => Arguments.Count(argument => closing.Closing.Bindings.Values.Contains(argument, ReferenceEqualityComparer.Instance)))?.Node
            ?? fallback;
        var use = new NameValue($"{name}<{string.Join(", ", Arguments.Select(WrittenArgument))}>");
        ReadOnlySpan<SlotValue> values = [symbol, use, .. details];

        if(node is not null)
        {
            diagnostics.ReportAtNodeTyped(descriptor, node, null, values);
        }
        else
        {
            diagnostics.ReportTyped(descriptor, new Absent(AbsenceReason.SyntheticWithoutRoot), values);
        }
    }

    private static string WrittenArgument(IMistType argument)
    {
        return argument is LiftedType { Value: TypePackValue pack }
            ? $"[{string.Join(", ", pack.Elements.Select(WrittenArgument))}]"
            : TypeDisplay.Mist(argument);
    }
}