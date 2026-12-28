using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The constraints a .NET extension places on the type parameters its receiver closes. The C# compiler drops an
/// extension whose constraints fail and calls another of the name that applies, so a failure is refused only where no
/// other it finds could take the call; it also looks in each namespace a dotted one is nested in, which Mist does not.
/// It converts the receiver of a call to a span, by tuple element or by variance, and that of a method group it does not.
/// A body over an open type parameter can be emitted once per closing, so an open argument is refused only what no
/// closing of it satisfies.
/// </summary>
internal static class ProjectedReceiverConstraints
{
    public static IReadOnlyList<(TypeArgumentClosing Closing, TypeParameterConstraint Constraint)> Refused(
        object node, AnalysisModel model, Scope? callSite)
    {
        var (method, receiver, supplied) = node switch
        {
            InvocationExpression call => (call.Method, Operands.ReceiverOf(call), call.Arguments.Count),
            FunctionReferenceExpression reference => (reference.Method, reference.Receiver, (reference.Type as IFunctionType)?.ParameterTypes.Count),
            _ => (null, null, null),
        };

        if(method is not { ClosedBlock: { DeclarationNode: null } block, BlockClosing: var closing })
        {
            return [];
        }

        var failures = Failures(block, closing, ((Expression)node).Node, model).ToList();
        return failures.Count > 0 && receiver is not null
            && HasRival(method, block, receiver, supplied, node is InvocationExpression, model, callSite) ? [] : failures;
    }

    private static IEnumerable<(TypeArgumentClosing Closing, TypeParameterConstraint Constraint)> Failures(
        ExtensionBlock block, TypeSubstitution closing, SyntaxNode node, AnalysisModel model)
    {
        return block.TypeParametersList.Where(parameter => !parameter.HasInvalidConstraints)
            .Select(parameter => new TypeArgumentClosing(parameter, closing.Apply(parameter, interner: null), node, closing))
            .SelectMany(each => ConstraintAnalyzer.CheckedConstraints(each.Parameter).Where(constraint => Fails(each, constraint, model))
                .Select(constraint => (each, constraint)));
    }

    private static bool Fails(TypeArgumentClosing closing, TypeParameterConstraint constraint, AnalysisModel model)
    {
        if(ConstraintAnalyzer.DecideArgument(closing, constraint, model.TypeInterner, model.Clones) is null)
        {
            return false;
        }

        return ConstraintAnalyzer.Closed(constraint, closing.Closing, model.TypeInterner) switch
        {
            TypeConstraint required => !Ancestry(closing.Argument, model).MayConvertTo(required.ConstraintType),
            ConstructorConstraint => IsSettled(closing.Argument, isKind: false, model),
            { Kind: TypeParameterConstraintKind.Class } => IsSettled(closing.Argument, isKind: true, model),
            _ => true,
        };
    }

    private static bool IsSettled(IMistType argument, bool isKind, AnalysisModel model)
    {
        var stored = EmittedType.Stored(argument, model.TypeInterner);

        return (OptionalUnion.InnerType(stored) ?? stored) switch
        {
            TypeParameter parameter => isKind && EmittedType.IsValue(parameter),
            UnionType union => !ContextKeys.IsOpen(union),
            _ => true,
        };
    }

    private static bool HasRival(
        Method chosen, ExtensionBlock block, Expression receiver, int? supplied, bool isCall, AnalysisModel model, Scope? callSite)
    {
        var imported = callSite is null ? null : ExtensionLookup.VisibleNamespaces(callSite);
        var enclosing = callSite is null ? [] : ExtensionLookup.EnclosingNamespaces(callSite);
        IReadOnlyList<IMistType> given = OptionalUnion.InnerType(receiver.Type) is { } inner ? [receiver.Type, inner] : [receiver.Type];
        var candidates = given.Select(type => (Type: type, Ancestry: Ancestry(type, model))).ToList();

        return model.Extensions.Any(other => !ReferenceEquals(other, block) && other.ResolvedReceiverType is { } taken && isVisible(other.NamespaceName)
            && other.MethodsList.Exists(method => method.Name == chosen.Name && Takes(method, supplied))
            && candidates.Exists(candidate => MayExtend(other, taken, candidate.Type, candidate.Ancestry, receiver.Node, isCall, model)));

        bool isVisible(string declaring)
        {
            return imported?.Contains(declaring) != false || enclosing.Any(name => name.StartsWith($"{declaring}.", StringComparison.Ordinal));
        }
    }

    private static bool Takes(Method method, int? supplied)
    {
        return supplied is not { } count || method.ParametersList.Exists(parameter => parameter.IsFlattened)
            || (count <= method.ParametersList.Count && method.ParametersList.Skip(count).All(parameter => parameter.HasNativeDefault));
    }

    private static bool MayExtend(
        ExtensionBlock block, IMistType taken, IMistType given, ClrAncestry ancestry, SyntaxNode node, bool isCall, AnalysisModel model)
    {
        var held = OptionalUnion.InnerType(taken) ?? taken;
        if(held is TypeParameter parameter && block.TypeParametersList.Contains(parameter))
        {
            return !Failures(block, TypeSubstitution.ForParameters([parameter], [given]), node, model).Any();
        }

        return (isCall && ancestry.MayPassAs(taken)) || (block.TypeParametersList.Count > 0 ? ancestry.MayClose(held) : ancestry.MayBe(held));
    }

    private static ClrAncestry Ancestry(IMistType type, AnalysisModel model)
    {
        return new ClrAncestry(type, model.TypeInterner, model.TypesByFQN);
    }
}