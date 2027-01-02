using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class MethodGroupFacts(
    MethodGroupExpression group, TypeInterner interner, Func<IMistType, IMistType>? constructTask) : IMethodGroupSelectionFacts
{
    public int? StatedTypeArity => group.StatedTypeArguments?.Count;

    public IReadOnlyList<IMethod> Candidates(bool lessSpecific)
    {
        return lessSpecific ? group.LessSpecific : group.Candidates;
    }

    public IReadOnlyList<IMistType>? StatedArguments(IMethod candidate)
    {
        return group.StatedArgumentsFor((Method)candidate);
    }

    public IReadOnlyList<IMistType>? Infer(IMethod candidate, IReadOnlyList<IMistType> parameters, IMistType? result)
    {
        return TypeArgumentInference.FromSignature((Method)candidate, parameters, result);
    }

    public IMethodGroupClosing Close(IMethod candidate, IReadOnlyList<IMistType>? arguments)
    {
        var method = (Method)candidate;
        var substitution = Receiver(method);
        if(arguments is not null)
        {
            substitution = substitution.Extend(TypeSubstitution.ForMethod(method, arguments));
        }

        return new Closing(method, substitution, ValuePack.Expand(method.ParametersList, substitution, interner), constructTask, interner);
    }

    public bool Same(IMistType declared, IMistType expected)
    {
        return (declared is TypeParameter && ReferenceEquals(declared, expected)) || ConversionRelation.IsIdentity(declared, expected);
    }

    public bool Proven(IMistType origin, IMistType destination)
    {
        return ConversionClassifier.AgreesUpToProof(origin, destination);
    }

    public bool Breaks(IMethodGroupClosing candidate, IReadOnlyList<IMethodGroupClosing> rivals)
    {
        var closing = (Closing)candidate;
        return OverloadResolution.BreaksOverload(closing.Method, closing.Substitution, Rivals(rivals), interner, group.CallerConditions);
    }

    public bool Defers(IMethodGroupClosing candidate, IReadOnlyList<IMethodGroupClosing> rivals)
    {
        var closing = (Closing)candidate;
        return OverloadResolution.DefersToOthers(closing.Method, closing.Substitution, Rivals(rivals), interner);
    }

    public IReadOnlyList<IMethodGroupClosing> WithoutHidden(IReadOnlyList<IMethodGroupClosing> candidates)
    {
        var closed = ByMethod(candidates);
        return OverloadResolution.WithoutHidden([.. closed.Keys], Receiver, interner)
            .ConvertAll(method => closed[method]);
    }

    public IReadOnlyList<IMethodGroupClosing> WithoutRefusedRivals(IReadOnlyList<IMethodGroupClosing> candidates)
    {
        var closed = ByMethod(candidates);
        return OverloadResolution.WithoutRefusedRivals([.. closed.Keys], method => ((Closing)closed[method]).Substitution, interner)
            .ConvertAll(method => closed[method]);
    }

    public IReadOnlyList<IMethodGroupClosing> MostSpecific(IReadOnlyList<IMethodGroupClosing> candidates)
    {
        var closed = ByMethod(candidates);
        return ExtensionRanking.MostSpecific([.. closed.Keys], method => method, interner)
            .ConvertAll(method => closed[method]);
    }

    public bool MoreSpecific(IMethodGroupClosing left, IMethodGroupClosing right)
    {
        return OverloadResolution.MoreSpecificSignature((Method)left.Method, (Method)right.Method, left.Parameters.Count);
    }

    public bool PrefersFixed(IMethodGroupClosing left, IMethodGroupClosing right, int? statedTypeArity)
    {
        return OverloadResolution.PrefersFixedTypeArity((Method)left.Method, (Method)right.Method, statedTypeArity, left.Parameters.Count);
    }

    public bool RefusedEnum(IMethodGroupClosing candidate)
    {
        return ((Closing)candidate).Refusal is not null;
    }

    internal static EnumBoundRefusal AnchoredRefusal(IMethodGroupClosing candidate, MethodGroupExpression group)
    {
        var refusal = ((Closing)candidate).Refusal!;
        return new EnumBoundRefusal(refusal.Argument, refusal.Bound, refusal.Parameter, refusal.Reason, group.Node);
    }

    private TypeSubstitution Receiver(Method candidate)
    {
        return TypeSubstitution.ForPath(group.ReceiverConstructed, group.Paths?.GetValueOrDefault(candidate), interner)
            .WithAssociatedTypes(group.SourceReceiver, candidate, interner);
    }

    private static Dictionary<Method, IMethodGroupClosing> ByMethod(IReadOnlyList<IMethodGroupClosing> candidates)
    {
        return candidates.ToDictionary(closing => (Method)closing.Method);
    }

    private static IEnumerable<(IOverload, TypeSubstitution)> Rivals(IReadOnlyList<IMethodGroupClosing> rivals)
    {
        return rivals.Select(rival => ((IOverload)rival.Method, ((Closing)rival).Substitution));
    }

    internal sealed class Closing(
        Method method, TypeSubstitution substitution, IReadOnlyList<Parameter> parameters,
        Func<IMistType, IMistType>? constructTask, TypeInterner interner) : IMethodGroupClosing
    {
        private (IMistType ReturnType, ClrCatchAdapter? Adapter)? adaptation;
        private bool readRefusal;

        public Method Method { get; } = method;
        public TypeSubstitution Substitution { get; } = substitution;
        public IReadOnlyList<Parameter> Parameters { get; } = parameters;
        public IMistType ReturnType => Adaptation.ReturnType;
        public ClrCatchAdapter? Adapter => Adaptation.Adapter;

        public EnumBoundRefusal? Refusal
        {
            get
            {
                if(!readRefusal)
                {
                    field = OverloadResolution.RefusedEnum(Method, Substitution, interner);
                    readRefusal = true;
                }

                return field;
            }
        }

        private (IMistType ReturnType, ClrCatchAdapter? Adapter) Adaptation =>
            adaptation ??= ClrCatch.Adapt(Method, Substitution.Apply(Method.ReturnType, interner), constructTask, interner);

        IMethod IMethodGroupClosing.Method => Method;
        IReadOnlyList<IParameter> IMethodGroupClosing.Parameters => Parameters;
    }
}