using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ReturnLengths
{
    private const TypePart LengthParts = TypePart.Arguments | TypePart.Constituent;

    public static (IMistType Type, IReadOnlyList<SlotCapture> Captures) Close(
        IMistType returnType, IReadOnlyList<Expression> arguments, Method selected, IReadOnlyList<ExpressionNode> written, BuilderContext context)
    {
        var steps = new ReturnSteps(arguments, selected, written, context);
        var closed = ReturnLengthSelection.Close(returnType, steps);
        return (closed, steps.Captures);
    }

    private sealed class ReturnSteps(
        IReadOnlyList<Expression> arguments, Method selected, IReadOnlyList<ExpressionNode> written, BuilderContext context) : IReturnLengthSteps
    {
        private List<SlotCapture>? captures;

        public IReadOnlyList<SlotCapture> Captures => captures is { } made ? made : [];
        public IEqualityComparer<IMistType> Identity => ReferenceEqualityComparer.Instance;
        public int ParameterCount => selected.ParametersList.Count;
        public int ArgumentCount => arguments.Count;
        public int WrittenCount => written.Count;

        public bool AnyHeld(IMistType type)
        {
            return TypeParts.Any(type, LengthParts, static part => part is ParameterValue);
        }

        public IMistType Rewrite(IMistType type, Func<IMistType, IMistType> replace)
        {
            return TypeParts.Rewrite(type, LengthParts, context.ProgramModel.TypeInterner, replace);
        }

        public bool IsHeld(IMistType type)
        {
            return type is ParameterValue;
        }

        public string HeldName(IMistType held)
        {
            return ((ParameterValue)held).Parameter.Name;
        }

        public IMistType HeldDomain(IMistType held)
        {
            return ((ParameterValue)held).Domain;
        }

        public string ParameterName(int position)
        {
            return selected.ParametersList[position].Name;
        }

        public string Written(int position, string fallback)
        {
            return SlotValueBinder.Written(written[position], fallback);
        }

        public IMistType Unknown(IMistType domain)
        {
            return context.ProgramModel.TypeInterner.GetOrCreateUnknownValue(domain);
        }

        public IReadOnlyList<ITypeParameter>? ArraySlots()
        {
            return (context.Resolver.LookupWellKnown(WellKnownTypes.Array) as IHasTypeParameters)?.TypeParametersList;
        }

        public bool IsDependent(ITypeParameter slot)
        {
            return ((TypeParameter)slot).IsDependent;
        }

        public IMistType? Capture(int position, ITypeParameter slot, string spelled)
        {
            var capture = SlotValueBinder.Capture(arguments[position], (TypeParameter)slot, spelled, context.ProgramModel.TypeInterner, converted: true);
            if(capture is null)
            {
                return null;
            }

            (captures ??= []).Add(capture);
            return capture.Value;
        }
    }
}