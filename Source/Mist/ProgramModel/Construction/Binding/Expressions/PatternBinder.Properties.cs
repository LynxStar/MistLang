using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PatternBinder
{
    /// <summary>
    /// The leading type establishes the receiver before members are resolved; its type test shares
    /// union discrimination and refinement binding with a standalone type pattern. Qualified names
    /// bypass the type-reference resolver, so aliases must be expanded before that test is bound.
    /// </summary>
    private static Pattern? BindPropertyPattern(
        PropertyPatternPrimaryPatternNode node,
        IMistType scrutineeType,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed)
    {
        var subpatterns = Subpatterns(node.Subpatterns);
        var steps = new PropertySteps(node, subpatterns, scrutineeType, bindingsPermitted, ctx, context);
        var receiver = PropertyReceiver.Of(scrutineeType, scrutineeFailed, ErrorType.Instance, steps);

        if(PropertySubpatterns.Bind(receiver, subpatterns.Count, ErrorType.Instance, steps, TypeReading.Instance) is not { } bound)
        {
            return null;
        }

        return new PropertyPattern(node, bound.NarrowedType, steps.Bound, steps.Binding, steps.TypeTest) { IsFailed = bound.IsFailed };
    }

    private static IReadOnlyList<PropertySubpatternNode> Subpatterns(PropertySubpatternListNode? list)
    {
        return list is null ? [] : GrammarRepetition.LeadAndRepeated(list.PropertySubpattern, list.PropertySubpatterns);
    }

    private sealed class PropertySteps(
        PropertyPatternPrimaryPatternNode node,
        IReadOnlyList<PropertySubpatternNode> subpatterns,
        IMistType scrutineeType,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context) : IPropertyReceiverSteps, IPropertySubpatternSteps
    {
        public List<PropertySubpattern> Bound { get; } = [];

        public LocalVariable? Binding { get; private set; }

        public TypeTestPattern? TypeTest { get; private set; }

        public IMistType Present(IMistType subject)
        {
            return OptionalLifting.NonVoidPortion(subject, context.ProgramModel.TypeInterner);
        }

        public TypeResolution? NamedType()
        {
            return node.TypeName is { } name
                ? context.Resolver.ResolveNamedTypeWithFailure(QualifiedNameHelper.Build(name), ctx.Scope, name)
                : null
                ;
        }

        public IMistType? SingleType(IMistType named)
        {
            var refused = false;
            var single = PackPosition.AsSingleType(named, ctx.Scope, node.TypeName!, context.Diagnostics, () => refused = true);
            return refused ? null : single;
        }

        public IMistType Expand(ITypeAlias alias)
        {
            return context.Resolver.ExpandAlias((TypeAlias)alias, typeArgs: null);
        }

        public bool IsFailed(ITypeAlias alias)
        {
            return ((TypeAlias)alias).IsFailed;
        }

        public IMistType Tested(IMistType named)
        {
            return CloneConversionBody.Tested(named, scrutineeType, ctx.Scope);
        }

        public TypeResolution Test(IMistType tested, bool isFailed)
        {
            TypeTest = BindTypeTest(node, tested, binding: null, scrutineeType, ctx, context, isFailed);
            return new TypeResolution(TypeTest.NarrowedType, TypeTest.IsFailed);
        }

        public SubpatternStorage Storage(int index, IMistType receiver)
        {
            var subpattern = subpatterns[index];
            var lookup = MemberResolution.ResolveStorage(receiver, subpattern.Name.Lexeme, subpattern, ctx.Scope, context);
            return new SubpatternStorage(lookup.Type, lookup.Found, lookup.Reported);
        }

        public TypeResult ThroughReceiver(TypeResult slot, IMistType receiver)
        {
            return InstanceSlotRead.ThroughReceiver(slot, MemberResolution.Answering(receiver) as ConstructedType, context.ProgramModel.TypeInterner);
        }

        public bool AnswersMembers(IMistType receiver)
        {
            return MemberResolution.AnswersMembers(receiver);
        }

        public bool IsMethodGroup(LookupResult found)
        {
            return found is MethodGroupResult;
        }

        public bool IsEnumMember(LookupResult found)
        {
            return found is EnumMemberResult;
        }

        public void Refuse(int index, IMistType receiver, SubpatternRefusal refusal)
        {
            var subpattern = subpatterns[index];
            var descriptor = refusal == SubpatternRefusal.Static
                ? ProgramModelDiagnostics.PatternSubpatternNotInstance
                : ProgramModelDiagnostics.PatternSubpatternNotStorage
                ;
            context.Diagnostics.ReportAtNodeTyped(
                descriptor, subpattern, null, DiagnosticSnapshot.Type(receiver), new NameValue(subpattern.Name.Lexeme));
        }

        public bool? BindMember(int index, LookupResult found, IMistType stored, bool isMemberFailed, bool isFailed)
        {
            var subpattern = subpatterns[index];
            if(Bind(subpattern.Pattern, stored, bindingsPermitted, ctx, context, isFailed) is not { } pattern)
            {
                return null;
            }

            Bound.Add(new PropertySubpattern(subpattern, MemberResolution.StorageName(found, subpattern.Name.Lexeme), pattern, stored, found)
            {
                IsMemberFailed = isMemberFailed,
            });
            return pattern.IsFailed;
        }

        public void Declare(IMistType receiver, bool isFailed)
        {
            if(node.Name is { } name)
            {
                Binding = PatternBinder.Declare(node, name, receiver, bindingsPermitted, ctx, context, isFailed);
            }
        }
    }
}