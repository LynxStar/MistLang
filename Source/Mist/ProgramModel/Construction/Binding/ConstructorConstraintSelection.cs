using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ConstructorConstraintSelection
{
    /// <summary>
    /// Admits what <see cref="Assignability"/> cannot refuse rather than what <see cref="ConversionRelation"/> can
    /// prove, because that relation declines conversions it does not know. The choice names no constructor: the
    /// constraint promises a signature, and which constructor answers it is each type argument's.
    /// </summary>
    public static OverloadChoice<Constructor> Judge(
        TypeParameter parameter, IReadOnlyList<Expression> arguments, Storm.Runtime.SyntaxNode node, BuilderContext context)
    {
        var choice = new OverloadChoice<Constructor> { Selected = null };
        var signatures = Signatures(parameter);
        var interner = context.ProgramModel.TypeInterner;

        if(parameter.HasInvalidConstraints || signatures.Exists(signature => Accepts(signature, arguments, interner)))
        {
            return choice;
        }

        choice.FailureExpression = OverloadFailure.Retain(arguments, node, context.Diagnostics, () =>
            context.Diagnostics.ReportAtNodeTyped(
                ProgramModelDiagnostics.NoMatchingConstructorConstraint, node, null,
                new NameValue(parameter.Name),
                new SequenceValue(SlotKind.Type, [.. arguments.Select(argument => (SlotValue)DiagnosticSnapshot.Type(argument.Type))]),
                new SequenceValue(SlotKind.Text, signatures.Count == 0
                    ? [new TextValue("none")]
                    : [.. signatures.Select(signature => (SlotValue)new TextValue($"new({string.Join(", ", signature.Select(TypeDisplay.Mist))})"))])));

        return choice;
    }

    private static List<IReadOnlyList<IMistType>> Signatures(TypeParameter parameter)
    {
        var signatures = parameter.ConstraintsList.OfType<ConstructorConstraint>().Select(constraint => constraint.ParameterTypes).ToList();

        if(ConstraintEntailment.GuaranteesKeyword(parameter, TypeParameterConstraintKind.Struct) && !signatures.Exists(signature => signature.Count == 0))
        {
            signatures.Insert(0, []);
        }

        return signatures;
    }

    private static bool Accepts(IReadOnlyList<IMistType> signature, IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        return signature.Count == arguments.Count
            && arguments.Zip(signature).All(pair => Assignability.Judge(pair.First, pair.Second, interner) is null);
    }

    public static Constructor? Find(ConcreteType type, TypeSubstitution closing, IReadOnlyList<IMistType> signature, TypeInterner? interner)
    {
        return type.ConstructorsList.Find(constructor =>
            !constructor.Modifiers.IsStatic
            && constructor.Modifiers.Accessibility == Accessibility.Public
            && constructor.ParametersList.Count == signature.Count
            && constructor.ParametersList.Select((parameter, i) =>
                ConversionRelation.IsIdentity(closing.Apply(parameter.Type, interner), signature[i])).All(same => same));
    }

    public static int SelectSignature(
        IReadOnlyList<IReadOnlyList<IMistType>> signatures, IReadOnlyList<IMistType> arguments, Func<IMistType, IMistType>? close = null)
    {
        var matching = Enumerable.Range(0, signatures.Count).Where(i => signatures[i].Count == arguments.Count).ToList();
        var exact = matching.Where(i => signatures[i].Zip(arguments).All(pair => ConversionRelation.IsIdentity(closed(pair.First), closed(pair.Second)))).ToList();
        if(exact.Count == 1)
        {
            return exact[0];
        }

        var applicable = matching.Where(i => signatures[i].Zip(arguments)
            .All(pair => ConversionRelation.IsImplicit(closed(pair.Second), closed(pair.First)))).ToList();
        var preferred = applicable.Where(i => applicable.All(j => i == j
            || signatures[i].Zip(signatures[j]).All(pair => ConversionRelation.IsWithin(pair.First, pair.Second)))).ToList();
        return preferred.Count == 1 ? preferred[0] : -1;

        IMistType closed(IMistType type)
        {
            return close is null ? type : close(type);
        }
    }
}