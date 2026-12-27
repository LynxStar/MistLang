using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The abstracts' slots a call does not meet only because of a constraint C# has no form of, such as readonly, or of a
/// part of a parameter's type C# leaves out, such as an array's length (<see cref="ErasedSlots"/>). C# finds
/// such a slot as good as the one the binder chose, and a cast that names the chosen abstract would box a struct, so the
/// slot takes a distinct name (<see cref="OverloadNames"/>). A program without such a call keeps every name.
/// </summary>
internal static class ErasedConstraints
{
    public static IReadOnlyCollection<Method> Rechosen(ProgramModelClass model, IEnumerable<MemberType> types)
    {
        var rivals = new HashSet<Method>(ReferenceEqualityComparer.Instance);
        var names = types.OfType<AbstractType>().SelectMany(type => type.MethodsList)
            .Where(slot => !slot.Modifiers.IsStatic && slot.TypeParametersList.Exists(parameter => !parameter.ConstraintsList.TrueForAll(IsCarried)))
            .Select(slot => slot.Name).ToHashSet(StringComparer.Ordinal);

        var erased = types.OfType<AbstractType>().SelectMany(type => type.MethodsList).Where(slot => !slot.Modifiers.IsStatic)
            .GroupBy(slot => slot.Name, StringComparer.Ordinal)
            .Where(alike => alike.Any(ErasedSlots.Rechosen) && alike.DistinctBy(slot => slot.DeclaringType).Skip(1).Any())
            .Select(alike => alike.Key).ToHashSet(StringComparer.Ordinal);

        if(names.Count == 0 && erased.Count == 0)
        {
            return rivals;
        }

        foreach(var root in EmittedSources.Bodies(model))
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                if(Call(node) is not ({ DeclaringType: AbstractType } selected, var receiver, var arguments) || (receiver?.Type ?? root.Owner) is not { } held)
                {
                    continue;
                }

                if(selected.TypeParametersList.Count > 0 && names.Contains(selected.Name))
                {
                    rivals.UnionWith(BoundSlots.Rechosen(EmissionFlow.Graphs.Clones, held, selected, arguments, model.TypeInterner, IsCarried)
                        .Where(slot => slot.ConstraintOverloadName == selected.ConstraintOverloadName));
                }

                if(erased.Contains(selected.Name))
                {
                    rivals.UnionWith(Erased(held, selected));
                }
            }
        }

        return rivals;
    }

    private static IEnumerable<Method> Erased(IMistType held, Method selected)
    {
        var chosen = selected.SourceDeclaration ?? selected;
        var reached = AbstractInheritance.Reached(AbstractDispatch.Bounds(held), interner: null).ToList();
        var signatures = reached.Where(each => ReferenceEquals(each.Definition, chosen.DeclaringType))
            .Select(each => OverloadSignature.Of(chosen, each.Substitution, interner: null)).ToHashSet(StringComparer.Ordinal);

        return reached.Where(each => !ReferenceEquals(each.Definition, chosen.DeclaringType))
            .SelectMany(each => each.Definition.MethodsList.Where(slot => !slot.Modifiers.IsStatic && AbsorbedOverloads.Rivals(slot, chosen) && ErasedSlots.Rechosen(slot, chosen) && !slot.ParametersList.Zip(chosen.ParametersList).Any(IsToldApart)
                && !signatures.Contains(OverloadSignature.Of(slot, each.Substitution, interner: null))))
            .SelectMany(slot => new[] { slot, chosen }.Where(IsRenamed).OrderByDescending(ErasedSlots.Rechosen).Take(1));
    }

    private static bool IsToldApart((Parameter Left, Parameter Right) pair)
    {
        var (left, right) = (BodyEmitter.Unaliased(pair.Left.Type), BodyEmitter.Unaliased(pair.Right.Type));
        return IsUnrelated(left, right) || IsUnrelated(right, left);
    }

    private static bool IsUnrelated(IMistType array, IMistType type)
    {
        return Indexability.ArrayElement(array) is not null && !ErasedSlots.Erases(type)
            && (type is ConstructedType constructed ? constructed.Definition : type) is ClassType { CastOperatorsList.Count: 0 }
            && !ConversionRelation.IsImplicit(array, type);
    }

    // DistinctAnswerEmitter writes no answer under another name for a dependent abstract.
    private static bool IsRenamed(Method slot)
    {
        return slot is { DeclarationNode: not null, DeclaringType: AbstractType definition } && !definition.TypeParametersList.Exists(parameter => parameter.IsDependent);
    }

    private static (Method? Selected, Expression? Receiver, IReadOnlyList<IMistType> Arguments)? Call(object node)
    {
        return node switch
        {
            InvocationExpression { Receiver: MemberAccessExpression access, DefaultClosing: null } call => (call.Method, access.Receiver, access.TypeArguments ?? []),
            InvocationExpression { Receiver: MethodReferenceExpression reference, DefaultClosing: null } call => (call.Method, null, reference.TypeArguments),
            FunctionReferenceExpression { DefaultClosing: null } reference => (reference.Method, reference.Receiver, reference.TypeArguments),
            _ => null,
        };
    }

    private static bool IsCarried(TypeParameterConstraint constraint)
    {
        return constraint is not KeywordConstraint
        { Kind: not (TypeParameterConstraintKind.Class or TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Stampable) };
    }
}