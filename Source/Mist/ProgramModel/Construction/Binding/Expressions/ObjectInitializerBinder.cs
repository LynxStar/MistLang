using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class ObjectInitializerBinder
{
    /// <summary>
    /// Empty for a block that assigns nothing AND for no block at all: C# reads them identically, so
    /// nothing downstream could act on a third state.
    /// </summary>
    internal static IReadOnlyList<ObjectInitializerAssignment> Bind(
        PropertyInitializerBlockNode? block,
        IMistType type,
        BindingContext ctx,
        BuilderContext context)
    {
        if(block?.Assignments is not { } assignments)
        {
            return [];
        }

        var bound = new List<ObjectInitializerAssignment>(1 + assignments.PropertyAssignments.Length);

        Add(assignments.PropertyAssignment, type, bound, ctx, context);

        foreach(var assignment in assignments.PropertyAssignments)
        {
            Add(assignment, type, bound, ctx, context);
        }

        return bound;
    }

    private static void Add(
        PropertyAssignmentNode assignment,
        IMistType type,
        List<ObjectInitializerAssignment> bound,
        BindingContext ctx,
        BuilderContext context)
    {
        if(assignment is not NamedPropertyAssignmentPropertyAssignmentNode named)
        {
            AddElement(assignment, type, bound, ctx, context);
            return;
        }

        var memberName = named.Name.Lexeme;
        var lookup = ResolveTarget(type, memberName, named, ctx.Scope, context);
        var (target, found) = lookup;
        var typeIsFailed = target is not null && AssignmentTargets.HasFailedMemberType(found);

        Expression value;

        using(ctx.PushTargetType(target, typeIsFailed))
        {
            value = ExpressionBinder.BindExpression(named.Value, ctx, context);
        }

        value = OwnedProvenance.At(
            context.ProgramModel.Clones,
            OwnedProvenance.OwnershipOf(found),
            ImplicitConversions.At(NewtypeLiterals.Admit(value, target, context.ProgramModel.TypeInterner, (ctx.Scope, context))!, target, context.ProgramModel.TypeInterner, (ctx.Scope, context)));

        bound.Add(new ObjectInitializerAssignment(named, MemberResolution.StorageName(found, memberName), value, target, member: found) { IsTargetFailed = lookup.Reported });
    }

    /// <summary>
    /// A COLLECTION element names no member and stands for a call to <c>Add</c>. The overload is resolved
    /// HERE even though emission writes the element back as C# initializer syntax for Roslyn to resolve
    /// again, so an element matching no Add is refused by the model rather than in the generated file.
    /// </summary>
    private static void AddElement(
        PropertyAssignmentNode assignment,
        IMistType type,
        List<ObjectInitializerAssignment> bound,
        BindingContext ctx,
        BuilderContext context)
    {
        if(Expression(assignment) is not { } expressionNode)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.CollectionInitializerNotSupported, assignment, null);

            return;
        }

        var value = ExpressionBinder.BindExpression(expressionNode, ctx, context);
        var (found, constructed, reported) = MemberResolution.Resolve(
            type, "Add", MemberVisibility.InstanceOnly, assignment, context, ctx.Scope);

        if(found is not MethodGroupResult { Methods.Count: > 0 } group)
        {
            if(!reported && StorageType(found) is { } stored)
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.NotCallable, assignment, null,
                    new NameValue("Add"), DiagnosticSnapshot.Type(stored), new OptionalValue(SlotKind.Sequence, null));
            }

            bound.Add(new ObjectInitializerAssignment(assignment, memberName: null, value, targetType: null) { IsTargetFailed = true });
            return;
        }

        if(group.Methods.Count > 1 && PositionArguments.IsChosenHere(group.Methods.Select(method => method.Modifiers)))
        {
            value = PositionArguments.Choose(value, ctx, context, tried => choose(tried).Selected);
        }

        var choice = choose(value);

        if(choice.Selected is null)
        {
            var failure = OverloadFailure.Retain(
                choice, group.Methods, [value], "method 'Add'", assignment, context.Diagnostics,
                frames: ProjectedWithholding.Frames(type, "Add"));
            bound.Add(new ObjectInitializerAssignment(assignment, memberName: null, failure, targetType: null));
            return;
        }

        var interner = context.ProgramModel.TypeInterner;
        var arguments = choice.Selected.TypeParametersList.ConvertAll(parameter => choice.Substitution.Apply(parameter, interner));
        context.ProgramModel.ConstructorConstraintClosures.RecordMethod(choice.Selected, arguments, choice.Substitution, assignment, ctx.Scope);

        var parameterTypes = choice.Selected.ParametersList.ConvertAll(parameter => choice.Substitution.Apply(parameter.Type, interner));

        bound.Add(new ObjectInitializerAssignment(
            assignment, memberName: null, ImplicitConversions.AtParameters([value], choice.Selected, parameterTypes, interner, (ctx.Scope, context))[0], targetType: null, choice.Selected)
        {
            AddParameterTypes = parameterTypes,
        });

        OverloadChoice<Method> choose(Expression element)
        {
            return ctx.Enums.Choose([element], context, () => OverloadResolution.Select(
                group.Methods, [element], constructed, null, context.ProgramModel.TypeInterner, [false], group.Paths, readsEnums: !ctx.Enums.IsWithheld), chosen => chosen);
        }
    }

    private static IMistType? StorageType(LookupResult found)
    {
        return found switch
        {
            FieldResult field => field.Field.Type,
            PropertyResult property => property.Property.Type,
            _ => null,
        };
    }

    private static ExpressionNode? Expression(PropertyAssignmentNode assignment)
    {
        return assignment is CollectionElementAssignmentPropertyAssignmentNode element
            ? element.Value
            : null;
    }

    private static MemberResolution.StorageLookup ResolveTarget(IMistType type, string memberName, SyntaxNode node, Scope boundIn, BuilderContext context)
    {
        var lookup = MemberResolution.ResolveStorage(type, memberName, node, boundIn, context);

        if(lookup.Type is null)
        {
            return lookup with { Reported = lookup.Reported || ReportNotStorage(lookup.Found, type, memberName, node, context) };
        }

        return lookup;
    }

    /// <summary>
    /// Tested for the kinds that DO exist and cannot be assigned, rather than for the absence of the
    /// two that can: <see cref="MemberResolution"/> already reports a missing or ambiguous member, and a
    /// negative test would call an ambiguous member not storage.
    /// </summary>
    private static bool ReportNotStorage(
        LookupResult found, IMistType type, string memberName, SyntaxNode node, BuilderContext context)
    {
        if(MemberResolution.IsStaticStorage(found))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InitializerTargetNotInstance, node, null, DiagnosticSnapshot.Type(type, type.Name), new NameValue(memberName));
            return true;
        }
        else if(found is MethodGroupResult or TypeResult or EnumMemberResult)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InitializerTargetNotAssignable, node, null, DiagnosticSnapshot.Type(type, type.Name), new NameValue(memberName));
            return true;
        }

        return false;
    }
}