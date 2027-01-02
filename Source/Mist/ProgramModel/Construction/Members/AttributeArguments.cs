using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class AttributeArguments(IMistType attribute, Scope scope, BuilderContext context) : IAttributeFacts
{
    private readonly TypeInterner interner = context.ProgramModel.TypeInterner;

    private readonly TypeSubstitution closing = TypeSubstitution.ForReceiver(attribute as ConstructedType);

    private readonly (MistType? Owner, MistAssembly? Assembly) site = AccessSite.Of(scope);

    public bool IsFailed => attribute is ErrorType;

    public CallForm? Select(AttributeTargeting targeting, IReadOnlyList<Expression> arguments, Storm.Runtime.SyntaxNode node)
    {
        var ranking = new Ranking(attribute, targeting, arguments, node, context);
        targeting.Select(arguments, ranking);
        return ranking.Form;
    }

    public LookupResult Member(string name)
    {
        return TypeMemberLookup.Find(attribute, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null));
    }

    public IMistType Closed(LookupResult member, IMistType declared)
    {
        return TypeSubstitution.ForMember(attribute as ConstructedType, member, interner).Apply(declared, interner);
    }

    public IReadOnlyList<IConstructor> Constructors()
    {
        return ExpressionBinder.ConstructorsOf(attribute);
    }

    public bool Admits(IConstructor candidate, IMistType declaring)
    {
        return MemberAccess.Admits(site.Owner, site.Assembly, candidate.Modifiers.Accessibility, (MistType)declaring);
    }

    public bool RefusesCreation(IConstructor candidate, IMistType declaring)
    {
        return MemberAccess.CreationRefuses(site.Owner, site.Assembly, candidate.Modifiers.Accessibility, (MistType)declaring);
    }

    public IAttributeSignature Signature(IConstructor candidate)
    {
        return new ExpandedSignature(ValuePack.Expand(((Constructor)candidate).ParametersList, closing, interner), closing, interner);
    }

    public ArrayLiteralExpressionPrimaryNode? Literal(ExpressionNode written)
    {
        return FlagsBinder.Literal(written);
    }

    public IEnumType? Flags(IMistType slot)
    {
        return FlagsTarget.Enum(slot, interner);
    }

    public bool TakesFlagsLiteral(IMistType slot)
    {
        return FlagsBinder.Target(slot, context) is not null;
    }

    public bool TakesLiteral(IMistType slot)
    {
        return FlagsTarget.TakesLiteral(slot, element => context.Resolver.ConstructArray(element, null), interner);
    }

    public IFailureValue? Trial(ExpressionNode literal, IMistType? target)
    {
        var ctx = new BindingContext(new BodyScope(new InitializerScope(scope)), returnType: null);
        var (bound, failed) = ctx.Attempt(context, (child, builder) =>
            ContextualExpressionTrials.BindAgainst(new UnboundContextualExpression(literal), target, child, builder), nestedScope: true);

        return failed ? null : bound;
    }

    public bool HoldsForeignElement(IFailureValue bound)
    {
        return FlagsBinder.HoldsForeignElement((Expression)bound, inSecondChoice: false, interner);
    }

    public IFailureValue Constant(IFailureValue argument)
    {
        return ClrConstant.Of((Expression)argument) ?? argument;
    }

    public IMistType Underlying(IMistType subject)
    {
        return OperatorAdmissibility.Underlying(subject);
    }

    public bool Converts(IMistType from, IMistType to)
    {
        return ConversionClassifier.Classify(from, to, interner) is ConversionKind.Identity or ConversionKind.Implicit;
    }

    public bool Implicit(IMistType from, IMistType to)
    {
        return ConversionClassifier.IsImplicit(from, to, interner);
    }

    public bool ConstantFits(IFailureValue constant, IMistType from, IMistType to)
    {
        return IntegralConstant.Fold((Expression)constant) is { } number && ConstantConversion.Fits(number, from, to);
    }

    public bool IsNumeric(IMistType subject)
    {
        return OperatorAdmissibility.IsNumeric(subject);
    }

    public bool? IsZeroLiteral(IFailureValue value)
    {
        return value is LiteralExpression literal ? IntegralConstant.Of(literal.Value) == 0 || literal.Value is 0D or 0F or 0M : null;
    }

    public IFailureValue? Negated(IFailureValue value)
    {
        return value is UnaryExpression { OperatorKind: UnaryOperatorKind.Negate } negated ? negated.Operand : null;
    }

    public bool FoldsToZero(IFailureValue value)
    {
        return IntegralConstant.Fold((Expression)value) == 0;
    }

    private sealed class ExpandedSignature(IReadOnlyList<Parameter> parameters, TypeSubstitution closing, TypeInterner interner) : IAttributeSignature
    {
        public bool HasFlattened => ValuePack.FlattenedSlot(parameters) is not null;

        public int ParameterCount => parameters.Count;

        public bool Accepts(int count)
        {
            return ValuePack.AcceptsCount(parameters, count);
        }

        public IMistType Whole(int count, int index)
        {
            return closing.Apply(ParameterAt(count, index).Type, interner);
        }

        public IMistType? Element(int count, int index)
        {
            return ValuePack.ElementOf(ParameterAt(count, index)) is { } element ? closing.Apply(element, interner) : null;
        }

        private Parameter ParameterAt(int count, int index)
        {
            return parameters[ValuePack.SlotOf(parameters, count, index)];
        }
    }

    private sealed class Ranking(
        IMistType attribute, AttributeTargeting targeting, IReadOnlyList<Expression> arguments, Storm.Runtime.SyntaxNode node,
        BuilderContext context) : IAttributeRanking
    {
        private OverloadChoice<Constructor>? choice;

        public CallForm? Form => choice?.Selected is null ? null : choice.Form;

        public bool Select(IReadOnlyList<IConstructor> matching)
        {
            choice = OverloadResolution.RankConstructors(
                [.. matching.Cast<Constructor>()], arguments, attribute as ConstructedType, context.ProgramModel.TypeInterner, targeting.Reaches);
            return choice.Selected is not null;
        }

        public void Refuse(IReadOnlyList<IConstructor> accessible)
        {
            OverloadFailure.Report(
                choice!, [.. accessible.Cast<Constructor>()], arguments, $"constructor '{MistType.StripArity(attribute.Name)}'", node, context.Diagnostics);
        }
    }
}