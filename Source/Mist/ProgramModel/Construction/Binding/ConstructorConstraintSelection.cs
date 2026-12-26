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
    /// <summary>
    /// Admits what <see cref="Assignability"/> cannot refuse rather than what <see cref="ConversionRelation"/> can
    /// prove, because that relation declines conversions it does not know.
    /// </summary>
    public static bool Admits(TypeParameter parameter, IReadOnlyList<Expression> arguments, BuilderContext context)
    {
        return parameter.HasInvalidConstraints || Signatures(parameter).Exists(signature =>
            signature.Count == arguments.Count && arguments.Zip(signature).All(pair => Fits(pair.First, pair.Second, context)));
    }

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
                    : [.. signatures.Select(signature => (SlotValue)new TextValue($"new({string.Join(", ", signature.Select(TypeDisplay.Diagnostic))})"))])));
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

    /// <summary>
    /// Whether every closing of <paramref name="parameter"/> can be constructed from these arguments. A constant that
    /// converts only by its value reaches a signature <see cref="SelectSignature"/> does not select, and one such
    /// signature leaves C# nothing to choose between.
    /// </summary>
    public static bool Promises(TypeParameter parameter, IReadOnlyList<Expression> arguments, IReadOnlyList<bool> writtenRef)
    {
        var signatures = parameter.ConstraintsList.OfType<ConstructorConstraint>().Select(constraint => constraint.ParameterTypes).ToList();
        if(arguments.Count == 0)
        {
            return signatures.Exists(signature => signature.Count == 0)
                || ConstraintEntailment.GuaranteesKeyword(parameter, TypeParameterConstraintKind.Struct);
        }

        return !writtenRef.Contains(true)
            && (SelectSignature(signatures, [.. arguments.Select(argument => argument.Type)]) >= 0
                || signatures.Count(signature => signature.Count == arguments.Count && signature.Zip(arguments).All(pair =>
                    ConversionRelation.IsImplicit(pair.Second.Type, pair.First) || ConstantConversion.Fits(pair.Second, pair.First))) == 1);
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
            || signatures[i].Zip(signatures[j]).All(pair => ConversionRelation.IsNarrower(pair.First, pair.Second)))).ToList();
        return preferred.Count == 1 ? preferred[0] : -1;

        IMistType closed(IMistType type)
        {
            return close is null ? type : close(type);
        }
    }
}