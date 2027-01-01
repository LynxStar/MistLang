using Mist.Common.Diagnostics;
using Mist.Generated;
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
        var interner = context.ProgramModel.TypeInterner;

        return argument is MethodGroupExpression group && !PriorFailure.Of(group)
            ? MethodGroupConversion.Accepts(group, target, interner, context.Resolver.ConstructTask)
            : Assignability.Judge(argument, target, interner) is null;
    }

    public static ErrorExpression Refuse(
        TypeParameter parameter, IReadOnlyList<Expression> arguments, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        var signatures = Signatures(parameter);

        if(node is TargetTypedNewExpressionPrimaryNode or TargetTypedNewExpressionNoArgsPrimaryNode)
        {
            return OverloadFailure.Retain(arguments, node, diagnostics, () => diagnostics.ReportAtNodeTyped(
                ProgramModelDiagnostics.TargetTypeNotConstructible, node, null, DiagnosticSnapshot.Type(parameter, parameter.Name)));
        }

        return OverloadFailure.Retain(arguments, node, diagnostics, () =>
            diagnostics.ReportAtNodeTyped(
                ProgramModelDiagnostics.NoMatchingConstructorConstraint, node, null,
                new NameValue(parameter.Name),
                new SequenceValue(SlotKind.Type, [.. arguments.Select(argument => (SlotValue)DiagnosticSnapshot.Type(argument.Type))]),
                new SequenceValue(SlotKind.Text, signatures.Count == 0
                    ? [new TextValue("none")]
                    : [.. signatures.Select(signature => (SlotValue)new TextValue($"new({string.Join(", ", signature.Select(TypeDisplay.Mist))})"))])));
    }

    public static List<IReadOnlyList<IMistType>> Signatures(TypeParameter parameter)
    {
        var signatures = parameter.ConstraintsList.OfType<ConstructorConstraint>().Select(constraint => constraint.ParameterTypes).ToList();

        if(ConstraintEntailment.GuaranteesKeyword(parameter, TypeParameterConstraintKind.Struct) && !signatures.Exists(signature => signature.Count == 0))
        {
            signatures.Insert(0, []);
        }

        return signatures;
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
        return type.ConstructorsList.Find(constructor =>
            IsOffered(constructor, signature.Count)
            && constructor.ParametersList.Select((parameter, i) =>
                IsSameInput(closing.Apply(parameter.Type, interner), signature[i])).All(same => same));
    }

    /// <summary>
    /// A constraint names types alone and its factory passes values, which a <c>readonly ref</c> parameter takes and a
    /// writable <c>ref</c> does not.
    /// </summary>
    public static bool IsOffered(Constructor constructor, int inputs)
    {
        return constructor.Modifiers is { IsStatic: false, Accessibility: Accessibility.Public }
            && constructor.ParametersList.Count == inputs
            && !constructor.ParametersList.Exists(parameter => parameter.Modifier is { IsRef: true, IsReadonly: false });
    }

    public static bool IsSameInput(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(left, right) || (left is TypeParameter parameter && parameter.IsSameParameter(right));
    }
}