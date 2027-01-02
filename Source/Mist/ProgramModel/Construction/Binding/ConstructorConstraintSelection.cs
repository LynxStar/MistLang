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
    public static bool Fits(Expression argument, IMistType target, BuilderContext context)
    {
        return ConstructorConstraintRules.Fits(argument, target, new ConstructorFit(context));
    }

    public static ErrorExpression Refuse(
        TypeParameter parameter, IReadOnlyList<Expression> arguments, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        if(ConstructorConstraintRules.NamesTarget(node))
        {
            return OverloadFailure.Retain(arguments, node, diagnostics, () => diagnostics.ReportAtNodeTyped(
                ProgramModelDiagnostics.TargetTypeNotConstructible, node, null, DiagnosticSnapshot.Type(parameter, parameter.Name)));
        }

        return OverloadFailure.Retain(arguments, node, diagnostics, () =>
            diagnostics.ReportAtNodeTyped(
                ProgramModelDiagnostics.NoMatchingConstructorConstraint, node, null,
                new NameValue(parameter.Name),
                new SequenceValue(SlotKind.Type, [.. arguments.Select(argument => (SlotValue)DiagnosticSnapshot.Type(argument.Type))]),
                new SequenceValue(SlotKind.Text, [.. ConstructorConstraintRules.Available(Signatures(parameter), TypeDisplay.Mist)
                    .Select(signature => (SlotValue)new TextValue(signature))])));
    }

    public static List<IReadOnlyList<IMistType>> Signatures(TypeParameter parameter)
    {
        return ConstructorConstraintRules.Signatures(
            parameter.ConstraintsList, ConstraintEntailment.GuaranteesKeyword(parameter, TypeParameterConstraintKind.Struct));
    }

    public static List<Constructor> Overloads(TypeParameter parameter)
    {
        return [.. Signatures(parameter).Select(signature => new Constructor(
            parameter.Name, parameter,
            [.. signature.Select((type, i) => new Parameter($"p{i}", type))],
            new MemberModifiers { Accessibility = Accessibility.Public }))];
    }

    public static Constructor? Find(ConcreteType type, TypeSubstitution closing, IReadOnlyList<IMistType> signature, TypeInterner? interner)
    {
        return (Constructor?)ConstructorConstraintRules.Find(type.ConstructorsList, signature, new Inputs(closing, interner));
    }

    public static bool IsOffered(Constructor constructor, int inputs)
    {
        return ConstructorConstraintRules.IsOffered(constructor, inputs);
    }

    public static bool IsSameInput(IMistType left, IMistType right)
    {
        return ConstructorConstraintRules.IsSameInput(left, right, Inputs.AsWritten);
    }

    private sealed class Inputs(TypeSubstitution closing, TypeInterner? interner) : IConstructorInputs
    {
        public static readonly Inputs AsWritten = new(TypeSubstitution.Empty, null);

        public IMistType Close(IMistType declared)
        {
            return closing.Apply(declared, interner);
        }

        public bool IsIdentity(IMistType left, IMistType right)
        {
            return ConversionRelation.IsIdentity(left, right);
        }

        public bool IsSameParameter(IMistType left, IMistType right)
        {
            return left is TypeParameter parameter && parameter.IsSameParameter(right);
        }
    }
}

internal sealed class ConstructorFit(BuilderContext context) : IConstructorFit
{
    public bool IsMethodGroup(IFailureValue value)
    {
        return value is MethodGroupExpression;
    }

    public bool IsFailed(IFailureValue value)
    {
        return PriorFailure.Of((Expression)value);
    }

    public bool AcceptsGroup(IFailureValue group, IMistType target)
    {
        return MethodGroupConversion.Accepts(
            (MethodGroupExpression)group, target, context.ProgramModel.TypeInterner, context.Resolver.ConstructTask);
    }

    public bool IsAssignable(IFailureValue value, IMistType target)
    {
        return Assignability.Judge((Expression)value, target, context.ProgramModel.TypeInterner) is null;
    }
}