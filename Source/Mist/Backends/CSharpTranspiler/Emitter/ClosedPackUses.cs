using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ClosedPackUses
{
    public static void Check(object node, DiagnosticBag diagnostics)
    {
        if(TypeNameEmitter.EmptyPackTypes is not { } types)
        {
            return;
        }

        foreach(var target in ValueTargets.Of(node, types))
        {
            var from = Actual(target.From);
            var to = Actual(target.To);
            if(!NeedsCheck(target.From, target.To, from, to))
            {
                continue;
            }

            var refusal = target.RequiresIdentity ? Assignability.JudgeByReference(from, to) : Assignability.Judge(from, to, types);
            if(refusal is not null)
            {
                using var at = EmissionDiagnostics.Enter(diagnostics, target.At);
                EmissionDiagnostics.RefuseOnce(refusal, Assignability.Reported(refusal, from, to, types));
            }
        }

        switch(node)
        {
            case SwapExpression swap:
                var left = Actual(swap.Left.Type);
                var right = Actual(swap.Right.Type);
                if(NeedsCheck(swap.Left.Type, swap.Right.Type, left, right) && !Assignability.Identical(left, right))
                {
                    EmissionDiagnostics.RefuseOnce(ProgramAnalysisDiagnostics.SwapTypesDiffer, DiagnosticSnapshot.Type(left), DiagnosticSnapshot.Type(right));
                }

                break;

            case InvocationExpression call:
                if(call is { Receiver: MemberAccessExpression access, Method.DeclaringType: AbstractType owner })
                {
                    CheckReceiver(access, owner, types);
                }

                if(BodyEmitter.CallTypeArguments(call) is var (arguments, parameters, _))
                {
                    CheckArguments(arguments, parameters, types);
                }

                break;

            case MemberAccessExpression { Member: PropertyResult { DeclaringType: AbstractType propertyOwner } } property:
                CheckReceiver(property, propertyOwner, types);
                break;
        }
    }

    private static bool NeedsCheck(IMistType first, IMistType second, IMistType left, IMistType right)
    {
        return (!ReferenceEquals(first, left) || !ReferenceEquals(second, right))
            && !MissingPackElements.IsMissing(left) && !MissingPackElements.IsMissing(right);
    }

    private static IMistType Actual(IMistType type)
    {
        if(type is not PackElementType { Projection: not null })
        {
            return type;
        }

        var closed = TypeNameEmitter.Closed(type);
        return closed is PackElementType { Projection: { } projection } element
            && Monomorph.InScope() is { } scope && scope.Binds(element.Pack) && scope.Expansion(element.Pack).Count == 0
            && SpreadProjectionEmitter.Elements(projection) is [var first, ..] ? first : closed;
    }

    private static void CheckReceiver(MemberAccessExpression access, AbstractType owner, TypeInterner types)
    {
        var receiver = access.Receiver.Type;
        if(receiver is PackElementType element && Actual(receiver) is var actual && !ReferenceEquals(actual, receiver))
        {
            var constraint = element.ConstraintsList.OfType<TypeConstraint>().FirstOrDefault(required =>
                ReferenceEquals(required.ConstraintType, owner) || (required.ConstraintType is ConstructedType construction && ReferenceEquals(construction.Definition, owner)));
            CheckConstraint(element.Pack, actual, constraint ?? new TypeConstraint(owner), TypeSubstitution.Empty.With(element.Pack, actual), types);
        }
    }

    private static void CheckArguments(IReadOnlyList<IMistType> arguments, IReadOnlyList<TypeParameter> parameters, TypeInterner types)
    {
        if(arguments.Count != parameters.Count || !arguments.Any(argument => argument is PackElementType))
        {
            return;
        }

        var actuals = arguments.Select(Actual).ToArray();
        var closing = TypeSubstitution.ForParameters(parameters, actuals);

        for(var i = 0; i < arguments.Count; i++)
        {
            var actual = actuals[i];
            if(!ReferenceEquals(actual, arguments[i]))
            {
                foreach(var constraint in ConstraintAnalyzer.CheckedConstraints(parameters[i]))
                {
                    CheckConstraint(parameters[i], actual, constraint, closing, types);
                }
            }
        }
    }

    private static void CheckConstraint(TypeParameter parameter, IMistType actual, TypeParameterConstraint constraint, TypeSubstitution closing, TypeInterner types)
    {
        if(!ConstraintAnalyzer.Admits(actual, constraint, closing, types, FlowGraphs.Shared.Clones))
        {
            EmissionDiagnostics.RefuseOnce(ProgramAnalysisDiagnostics.ConstraintNotSatisfied, DiagnosticSnapshot.Type(actual),
                new OptionalValue(SlotKind.Type, constraint is TypeConstraint typed ? DiagnosticSnapshot.Type(closing.Apply(typed.ConstraintType, types)) : null),
                new OptionalValue(SlotKind.Name, constraint is TypeConstraint ? null : new NameValue(constraint.Kind.ToString().ToLowerInvariant())),
                new NameValue(parameter.Name), new OptionalValue(SlotKind.Name, null));
        }
    }
}