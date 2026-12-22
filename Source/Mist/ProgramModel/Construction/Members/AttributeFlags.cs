using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

/// <summary>
/// Which array literals among an attribute's arguments build a value of a flags enum. The model chooses no
/// constructor for an attribute, C# does, so a literal is one only where every constructor left agrees on it.
/// A constructor is left unless C# is sure to refuse it: an argument is emitted without a cast, and a constant
/// whose value is not read here counts as a zero, which fits every integral type and every enum.
/// </summary>
internal sealed class AttributeFlags(IMistType attribute, Scope scope, BuilderContext context)
{
    private readonly TypeInterner interner = context.ProgramModel.TypeInterner;

    public EnumType? Named(string name)
    {
        var found = TypeMemberLookup.Find(attribute, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null));
        var declared = found switch
        {
            PropertyResult property => property.Property.Type,
            FieldResult field => field.Field.Type,
            _ => null,
        };

        return declared is null
            ? null
            : FlagsTarget.Enum(TypeSubstitution.ForMember(attribute as ConstructedType, found, interner).Apply(declared, interner), interner);
    }

    public IReadOnlyList<EnumType?> Positional(IReadOnlyList<Expression> arguments)
    {
        var none = new EnumType?[arguments.Count];

        if(!arguments.Any(argument => argument is UnboundContextualExpression))
        {
            return none;
        }

        var signatures = Signatures(arguments.Count);

        if(signatures.Exists(slots => Takes(slots, arguments, FitsAsArray)))
        {
            return none;
        }

        var taking = signatures.FindAll(slots => Takes(slots, arguments, (literal, slot) => FitsAsArray(literal, slot) || FitsAsFlags(literal, slot)));
        var agreeing = taking.Count == 0 ? signatures : taking;

        return [.. arguments.Select((argument, i) => argument is UnboundContextualExpression ? Shared(agreeing.Select(slots => slots[i])) : null)];
    }

    public void RequireMembers(Expression argument)
    {
        foreach(var literal in BodyWalker.DescendantsAndSelf(argument).OfType<FlagsLiteralExpression>())
        {
            foreach(var element in literal.Elements.Where(element => !IsConstant(element, literal.Type) && !PriorFailure.Of(element)))
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AttributeFlagNotMember, element.Node, null, DiagnosticSnapshot.Type(literal.Type));
            }
        }
    }

    private static bool IsConstant(Expression element, EnumType flags)
    {
        return element is FlagsLiteralExpression
            || (element is MemberAccessExpression { Member: EnumMemberResult member } && ReferenceEquals(member.DeclaringType, flags));
    }

    private List<IReadOnlyList<IMistType>> Signatures(int count)
    {
        var closing = TypeSubstitution.ForReceiver(attribute as ConstructedType);
        var (owner, assembly) = AccessSite.Of(scope);

        return [.. ExpressionBinder.ConstructorsOf(attribute)
            .Where(constructor => constructor.DeclaringType is not { } declaring
                || (MemberAccess.Admits(owner, assembly, constructor.Modifiers.Accessibility, declaring)
                    && !MemberAccess.CreationRefuses(owner, assembly, constructor.Modifiers.Accessibility, declaring)))
            .Select(constructor => ValuePack.Expand(constructor.ParametersList, closing, interner))
            .Where(parameters => ValuePack.AcceptsCount(parameters, count))
            .SelectMany(parameters => Forms(parameters, count, closing))];
    }

    private IEnumerable<IReadOnlyList<IMistType>> Forms(IReadOnlyList<Parameter> parameters, int count, TypeSubstitution closing)
    {
        if(count == parameters.Count || ValuePack.FlattenedSlot(parameters) is null)
        {
            yield return slots(parameter => parameter.Type);
        }

        if(ValuePack.FlattenedSlot(parameters) is not null)
        {
            yield return slots(parameter => ValuePack.ElementOf(parameter) ?? parameter.Type);
        }

        IReadOnlyList<IMistType> slots(Func<Parameter, IMistType> type)
        {
            return [.. Enumerable.Range(0, count).Select(i => closing.Apply(type(parameters[ValuePack.SlotOf(parameters, count, i)]), interner))];
        }
    }

    private bool Takes(IReadOnlyList<IMistType> slots, IReadOnlyList<Expression> arguments, Func<UnboundContextualExpression, IMistType, bool> fits)
    {
        return arguments.Zip(slots).All(pair => pair.First is UnboundContextualExpression literal
            ? fits(literal, pair.Second)
            : PriorFailure.Of(pair.First) || Reaches(pair.First, pair.Second));
    }

    private bool Reaches(Expression argument, IMistType slot)
    {
        var constant = ClrConstant.Of(argument) ?? argument;
        var type = OperatorAdmissibility.Underlying(ResultTypes.Of(constant.Type)?.Success ?? constant.Type);
        slot = OperatorAdmissibility.Underlying(slot);

        return (ConversionClassifier.IsImplicit(type, slot, interner) && !NeedsCast(type, slot))
            || ConstantConversion.Fits(IntegralConstant.Fold(constant) ?? 0, type, slot)
            || (slot is EnumType && OperatorAdmissibility.IsNumeric(type) && MayBeZero(constant));
    }

    private static bool NeedsCast(IMistType type, IMistType slot)
    {
        return type is EnumType && OperatorAdmissibility.IsNumeric(slot);
    }

    private static bool MayBeZero(Expression argument)
    {
        return argument switch
        {
            LiteralExpression literal => IntegralConstant.Of(literal.Value) == 0 || literal.Value is 0D or 0F or 0M,
            UnaryExpression { OperatorKind: UnaryOperatorKind.Negate } negated => MayBeZero(negated.Operand),
            _ => (IntegralConstant.Fold(argument) ?? 0) == 0,
        };
    }

    private bool FitsAsArray(UnboundContextualExpression literal, IMistType slot)
    {
        var isEmpty = FlagsBinder.Literal(literal.Syntax) is { Elements: null };

        if(isEmpty && FlagsBinder.Target(slot, context) is not null)
        {
            return false;
        }

        var (bound, failed) = Trial(literal, isEmpty ? slot : null);

        return !failed && ConversionClassifier.IsImplicit(bound.Type, slot, interner);
    }

    private bool FitsAsFlags(UnboundContextualExpression literal, IMistType slot)
    {
        return FlagsTarget.Enum(slot, interner) is { } flags
            && Trial(literal, flags) is { Failed: false, Bound: var bound }
            && !FlagsBinder.HoldsForeignElement(bound, inSecondChoice: false, interner);
    }

    private (Expression Bound, bool Failed) Trial(UnboundContextualExpression literal, IMistType? target)
    {
        var ctx = new BindingContext(new BodyScope(new InitializerScope(scope)), returnType: null);

        return FlagsBinder.Trial(() => ContextualExpressionTrials.BindAgainst(literal, target, ctx, context), ctx, context);
    }

    private EnumType? Shared(IEnumerable<IMistType> slots)
    {
        return slots.Where(slot => FlagsTarget.TakesLiteral(slot, element => context.Resolver.ConstructArray(element, null), interner))
            .Select(slot => FlagsTarget.Enum(slot, interner)).Distinct().ToList() is [var only] ? only : null;
    }
}