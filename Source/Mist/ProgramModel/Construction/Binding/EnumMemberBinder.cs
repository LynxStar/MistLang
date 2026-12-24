using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Phase 3 for an enum's variants: binds every written value and SYNTHESIZES the omitted ones, so
/// each variant leaves with an expression of its own. An enum with no annotation whose variants write
/// values takes its base from them first -- their one type, or the union of their types (enums spec,
/// Requirement 3.1 and 3.2) -- so the written values bind with no target, the base being what they decide.
/// <para>
/// Synthesizing rather than leaving the gap for emission keeps the answer in one place: a backend
/// that re-derived an omitted value would reimplement the inference rules, and one that re-emitted a
/// WRITTEN value from the syntax would read a source the model has already resolved.
/// </para>
/// </summary>
internal static class EnumMemberBinder
{
    public static void BindAll(EnumType enumType, BuilderContext context)
    {
        var underlying = enumType.UnderlyingType ??= InferredBase(enumType, context);

        if(underlying is ErrorType)
        {
            return;
        }

        // Counting on is relative to whatever the previous variant ended up with, written or
        // inferred -- NOT to the last explicit value, which repeats after two omissions in a row.
        // No previous variant counts from zero; a previous variant whose constant cannot be folded
        // is a third state, and the one that must not be guessed at.
        if(enumType.IsFlags)
        {
            BindSet(enumType, underlying, context);
            return;
        }

        Int128 previous = -1;
        var countable = true;

        foreach(var member in enumType.MembersList)
        {
            member.Value = member.Value switch
            {
                null => Infer(member, enumType, underlying, previous, countable, context),
                UnresolvedExpression written => BodyBinder.BindInitializer(written, underlying, enumType.Scope, context),
                var bound => bound,
            };

            if(IntegralConstant.Fold(member.Value) is { } constant)
            {
                previous = constant;
                countable = true;
            }
            else
            {
                countable = false;
            }
        }
    }

    /// <summary>
    /// Exploration (specs/packed-structs/explore-values.md): a member with no value takes the next free position,
    /// and a member written as an array literal of earlier members is the combination of them.
    /// </summary>
    private static void BindSet(EnumType enumType, IMistType underlying, BuilderContext context)
    {
        var next = 0;

        foreach(var member in enumType.MembersList)
        {
            var node = (Storm.Runtime.SyntaxNode?)member.DeclarationNode ?? enumType.DeclarationNode!;

            if(member.Value is UnresolvedExpression written)
            {
                var bound = BodyBinder.BindInitializer(written, enumType, enumType.Scope, context);
                member.Value = bound is FlagsLiteralExpression literal && Combined(literal) is { } combined
                    ? new LiteralExpression(node, combined, underlying)
                    : bound;
            }
            else if(member.Value is null && next < 31)
            {
                member.Value = new LiteralExpression(node, 1 << next++, underlying);
            }
            else if(member.Value is null)
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.EnumVariantValueOutOfRange, node, null, new NameValue(member.Name), new QuantityValue((Int128)1 << next), DiagnosticSnapshot.Type(underlying));
            }
        }
    }

    private static int? Combined(FlagsLiteralExpression literal)
    {
        var bits = 0;

        foreach(var element in literal.Elements)
        {
            var part = element switch
            {
                FlagsLiteralExpression nested => Combined(nested),
                MemberAccessExpression { Member: EnumMemberResult { Member.Value: LiteralExpression { Value: int value } } } => value,
                _ => null,
            };

            if(part is null)
            {
                return null;
            }

            bits |= part.Value;
        }

        return bits;
    }

    private static IMistType InferredBase(EnumType enumType, BuilderContext context)
    {
        var written = new List<IMistType>();

        foreach(var member in enumType.MembersList)
        {
            member.Value = BodyBinder.BindInitializer(member.Value, null, enumType.Scope, context);

            if(member.Value?.Type is { } type and not ErrorType)
            {
                written.Add(type);
            }
        }

        return written.Count == 0 ? ErrorType.Instance : context.ProgramModel.TypeInterner.GetOrCreateUnionType(written);
    }

    private static Expression? Infer(
        EnumMember member,
        EnumType enumType,
        IMistType underlying,
        Int128 previous,
        bool countable,
        BuilderContext context)
    {
        var node = (Storm.Runtime.SyntaxNode?)member.DeclarationNode ?? enumType.DeclarationNode!;

        if(underlying.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName)
        {
            return new LiteralExpression(node, member.Name, underlying);
        }

        if(!IntegralConstant.IsIntegral(underlying))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.EnumVariantValueNotInferable, node, null, new NameValue(member.Name), DiagnosticSnapshot.Type(underlying));
            return null;
        }

        if(!countable)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.EnumVariantValueNotCountable, node, null, new NameValue(member.Name));
            return null;
        }

        var value = previous + 1;

        if(IntegralConstant.Box(value, underlying) is not { } boxed)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.EnumVariantValueOutOfRange, node, null, new NameValue(member.Name), new QuantityValue(value), DiagnosticSnapshot.Type(underlying));
            return null;
        }

        return new LiteralExpression(node, boxed, underlying);
    }
}