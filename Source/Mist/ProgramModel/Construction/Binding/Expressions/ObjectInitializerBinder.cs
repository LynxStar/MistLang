using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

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
        if(ObjectInitializers.Entries(block) is not { } entries)
        {
            return [];
        }

        var bound = new List<ObjectInitializerAssignment>(1 + entries.PropertyAssignments.Length);
        ObjectInitializers.Bind(entries, new Steps(type, bound, ctx, context));
        return bound;
    }

    private sealed class Steps(
        IMistType type, List<ObjectInitializerAssignment> bound, BindingContext ctx, BuilderContext context) : IInitializerSteps
    {
        private TypeInterner Interner => context.ProgramModel.TypeInterner;

        public InitializerStorage Storage(NamedPropertyAssignmentPropertyAssignmentNode entry)
        {
            var lookup = MemberResolution.ResolveStorage(type, entry.Name.Lexeme, entry, ctx.Scope, context);
            return new InitializerStorage(lookup.Type, lookup.Found, lookup.Reported);
        }

        public IReadOnlyList<IMethod>? Methods(LookupResult found)
        {
            return (found as MethodGroupResult)?.Methods;
        }

        public bool IsEnumMember(LookupResult found)
        {
            return found is EnumMemberResult;
        }

        public bool IsTypeFailed(LookupResult found)
        {
            return AssignmentTargets.HasFailedMemberType(found);
        }

        public void Refuse(NamedPropertyAssignmentPropertyAssignmentNode entry, InitializerRefusal refusal)
        {
            var descriptor = refusal == InitializerRefusal.Static
                ? ProgramModelDiagnostics.InitializerTargetNotInstance
                : ProgramModelDiagnostics.InitializerTargetNotAssignable
                ;
            context.Diagnostics.ReportAtNodeTyped(descriptor, entry, null, DiagnosticSnapshot.Type(type), new NameValue(entry.Name.Lexeme));
        }

        public void RefuseForm(PropertyAssignmentNode entry)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.CollectionInitializerNotSupported, entry, null);
        }

        public void RefuseCall(PropertyAssignmentNode entry, IMistType stored)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.NotCallable, entry, null,
                new NameValue("Add"), DiagnosticSnapshot.Type(stored), new OptionalValue(SlotKind.Sequence, null));
        }

        public IFailureValue Value(ExpressionNode written)
        {
            return ExpressionBinder.BindExpression(written, ctx, context);
        }

        public IFailureValue ValueFor(ExpressionNode written, IMistType? target, bool isFailed)
        {
            using(ctx.PushTargetType(target, isFailed))
            {
                return ExpressionBinder.BindExpression(written, ctx, context);
            }
        }

        public IFailureValue Admit(IFailureValue value, IMistType? target)
        {
            return NewtypeLiterals.Admit((Expression)value, target, Interner, (ctx.Scope, context))!;
        }

        public IFailureValue Convert(IFailureValue value, IMistType? target)
        {
            return ImplicitConversions.At((Expression)value, target, Interner, (ctx.Scope, context));
        }

        public IFailureValue Own(IFailureValue value, LookupResult found)
        {
            return OwnedProvenance.At(context.ProgramModel.Clones, OwnedProvenance.OwnershipOf(found), (Expression)value);
        }

        public InitializerMember FindAdd(PropertyAssignmentNode entry)
        {
            var (found, constructed, reported) = MemberResolution.Resolve(
                type, "Add", MemberVisibility.InstanceOnly, entry, context, ctx.Scope);
            return new InitializerMember(found, constructed, reported);
        }

        public IInitializerChoice Choose(PropertyAssignmentNode entry, InitializerMember add, IFailureValue value)
        {
            return new AddChoice(type, entry, (MethodGroupResult)add.Found, (ConstructedType?)add.Constructed, (Expression)value, ctx, context);
        }

        public void Assign(
            NamedPropertyAssignmentPropertyAssignmentNode entry, IFailureValue value, IMistType? target, LookupResult found, bool isTargetFailed)
        {
            bound.Add(new ObjectInitializerAssignment(
                entry, MemberResolution.StorageName(found, entry.Name.Lexeme), (Expression)value, target, member: found)
            {
                IsTargetFailed = isTargetFailed,
            });
        }

        public void Append(
            PropertyAssignmentNode entry, IFailureValue value, IInitializerChoice? selected, IReadOnlyList<IMistType>? parameterTypes, bool isTargetFailed)
        {
            var add = (AddChoice?)selected;
            bound.Add(new ObjectInitializerAssignment(
                entry, memberName: null, (Expression)value, targetType: null, add?.Method, form: add?.Form)
            {
                AddParameterTypes = parameterTypes,
                IsTargetFailed = isTargetFailed,
            });
        }
    }

    private sealed class AddChoice(
        IMistType type,
        PropertyAssignmentNode entry,
        MethodGroupResult group,
        ConstructedType? constructed,
        Expression value,
        BindingContext ctx,
        BuilderContext context) : IInitializerChoice
    {
        private readonly OverloadChoice<Method> choice = ctx.Enums.Choose([value], context, () => OverloadResolution.Select(
            group.Methods, [value], constructed, null, context.ProgramModel.TypeInterner, [false], group.Paths, readsEnums: !ctx.Enums.IsWithheld), chosen => chosen);

        public Method? Method => choice.Selected;

        public CallForm Form => choice.Form;

        public IMethod? Selected => choice.Selected;

        public IMistType Close(IMistType declared)
        {
            return choice.Substitution.Apply(declared, context.ProgramModel.TypeInterner);
        }

        public void Record(IReadOnlyList<IMistType> arguments)
        {
            context.ProgramModel.ConstructorConstraintClosures.RecordMethod(choice.Selected!, arguments, choice.Substitution, entry, ctx.Scope);
        }

        public IFailureValue Convert()
        {
            return ImplicitConversions.AtParameters([value], choice.Form, context.ProgramModel.TypeInterner, (ctx.Scope, context))[0];
        }

        public IFailureValue Retain()
        {
            return OverloadFailure.Retain(
                choice, group.Methods, [value], "method 'Add'", entry, context.Diagnostics,
                frames: ProjectedWithholding.Frames(type, "Add"));
        }
    }
}