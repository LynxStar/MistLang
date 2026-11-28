using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal sealed record HandOut(MistDiagnostic Descriptor, Expression? Value, IMistType From, IMistType To, SyntaxNode At, IReadOnlyList<Expression> About)
{
    public bool OfThis { get; init; }

    public string Shown => (OfThis ? "this" : Value is null ? null : HandOuts.Spelled(Value)) is { } path ? $"'{path}'" : "this value";
}

/// <summary>
/// ownership-v3 Requirement 2: an Owned_Value is never bound, assigned, passed, returned, stored or captured where a
/// Shared_Reference is expected, nor made the receiver of a member whose <c>this</c> is one (2.3). Each decision
/// reads types only. A refused hand-out never runs, so it changes no state (2.4): <see cref="For"/> names the values
/// the ownership flow leaves alone. One mistake gets one report, so a destination another rule refuses -- a tier the
/// declaration rules refuse, a field the field rules refuse -- and a value inside a closure the capture rule refuses
/// are skipped. A .NET-declared parameter or setter takes what it is given (11.1, which 2.6 puts first), and a .NET
/// member called on an owned value is <see cref="ClrBoundary"/>'s refusal (11.2).
/// </summary>
internal static class HandOuts
{
    public static bool Refuses(IMistType from, IMistType to, CloneDerivation clones, TypeInterner? interner)
    {
        from = OwnedTypes.Unwrapped(from);
        to = OwnedTypes.Unwrapped(to);

        if(from is ErrorType || to is ErrorType || !OwnedTypes.IsOwnedValue(from, clones))
        {
            return false;
        }

        if(from is UnionType union)
        {
            return union.Constituents.Any(constituent => OwnedTypes.IsOwnedValue(constituent, clones)
                && Converts(constituent, to, interner) && Refuses(constituent, to, clones, interner));
        }

        if(ValueTargets.Elements(from) is { } elements && ValueTargets.Elements(to) is { } targets && elements.Count == targets.Count)
        {
            return elements.Where((element, i) => Refuses(element, targets[i], clones, interner)).Any();
        }

        if(to is UnionType destination)
        {
            return !destination.Constituents.Any(constituent => OwnedTypes.IsOwnedType(constituent, clones) && Converts(from, constituent, interner));
        }

        return !OwnedTypes.IsOwnedType(to, clones);
    }

    public static bool RefusesAny(IEnumerable<(IMistType From, IMistType To)> pairs, CloneDerivation clones, TypeInterner? interner)
    {
        return pairs.Any(pair => Refuses(pair.From, pair.To, clones, interner));
    }

    public static bool Unproven(IMistType operand, IMistType result, CloneDerivation clones, TypeInterner? interner)
    {
        return OwnedTypes.Unwrapped(operand) is not ErrorType && OwnedTypes.IsOwnedValue(result, clones) && !OwnedTypes.IsOwnedType(operand, clones)
            && ConversionClassifier.Classify(operand, result, interner) is not (ConversionKind.Identity or ConversionKind.Implicit);
    }

    public static IMistType? ReceiverRefusal(Method callee, IMistType receiver, CloneDerivation clones, TypeInterner? interner)
    {
        if(!OwnedTypes.IsOwnedValue(receiver, clones) || callee.Modifiers.IsStatic)
        {
            return null;
        }

        if(callee.DeclaringType is AbstractType abstraction && callee.Body is not null)
        {
            return abstraction;
        }

        return callee.DeclaringBlock?.ResolvedReceiverType is { } extended && OwnedTypes.Unwrapped(extended) is not (TypeParameter or ErrorType)
            && !OwnedTypes.IsOwnedType(extended, clones) ? callee.BlockClosing.Apply(extended, interner) : null;
    }

    public static bool Taken(Method? callee, object? destination)
    {
        return destination switch
        {
            Parameter => ForeignMembers.Is(callee),
            Property or Indexer => ForeignMembers.Is(destination),
            _ => false,
        };
    }

    public static Parameter Declared(Method? callee, Parameter parameter)
    {
        return parameter.DeclarationNode is null && callee?.SourceDeclaration is { } source && callee.ParametersList.IndexOf(parameter) is var index and >= 0
            && index < source.ParametersList.Count ? source.ParametersList[index] : parameter;
    }

    public static IReadOnlySet<Expression> For(object root, AnalysisContext context)
    {
        return FlowGraphs.Shared.HandOutsOf(root, body =>
        {
            var refused = new HashSet<Expression>(ReferenceEqualityComparer.Instance);

            var nodes = BodyWalker.DescendantsAndSelf(body).ToList();

            foreach(var found in Of(nodes, context))
            {
                if(found.Value is { } value)
                {
                    Leaves(value, found.To, context, refused);
                }
            }

            foreach(var obligation in ClrBoundary.Obligations(nodes, context.Model.Clones))
            {
                _ = refused.Add(obligation.Value);
                refused.UnionWith(OwnershipAnalyzer.Selected(obligation.Value));
            }

            return refused;
        });
    }

    public static IEnumerable<HandOut> Of(IEnumerable<object> nodes, AnalysisContext context)
    {
        var list = nodes.ToList();
        var invoked = new HashSet<Expression>(list.OfType<InvocationExpression>().Select(call => call.Receiver), ReferenceEqualityComparer.Instance);
        var judged = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var reported = new HashSet<(SyntaxNode, IMistType, IMistType)>();
        var captured = Captured(list, context);
        var interner = context.Model.TypeInterner;

        foreach(var node in list)
        {
            foreach(var target in ValueTargets.Of(node, interner).Concat(ValueTargets.Conversions(node)).Concat(Operands(node)))
            {
                if(Judge(target, context, captured) is { } found && (found.Value is null ? reported.Add((found.At, found.From, found.To)) : judged.Add(found.Value)))
                {
                    yield return found;
                }
            }

            if(node is Expression expression && captured.Contains(expression))
            {
                continue;
            }

            foreach(var found in Held(node, context, invoked).Where(found => found.Value is null || !OwnershipAnalyzer.Selected(found.Value).Any(captured.Contains)))
            {
                yield return found;
            }
        }
    }

    public static IEnumerable<HandOut> Declared(AnalysisContext context)
    {
        var interner = context.Model.TypeInterner;
        var targets = context.Types.SelectMany(type => ValueTargets.Declared(type, interner)).Concat(context.Extensions.SelectMany(ValueTargets.Getters));

        return targets.Select(target => Judge(target, context, [])).OfType<HandOut>();
    }

    private static HandOut? Judge(ValueTarget target, AnalysisContext context, HashSet<Expression> captured)
    {
        var clones = context.Model.Clones;

        if(target.At is not { } at || Taken(target.Callee, target.Destination) || RefusedElsewhere(target, clones)
            || (target.Value is { } held && OwnershipAnalyzer.Selected(held).Any(captured.Contains)))
        {
            return null;
        }

        var from = target.Value is { } value ? Source(value).Type : target.From;

        if(target.Converts && ConversionClassifier.Classify(from, target.To, context.Model.TypeInterner) == ConversionKind.None)
        {
            return null;
        }

        if(target.Narrows && Unproven(from, target.To, clones, context.Model.TypeInterner))
        {
            return new HandOut(ProgramAnalysisDiagnostics.UnprovenOwnedValue, target.Value, from, target.To, at, target.About);
        }

        var to = target.Destination is Parameter declared && ValuePack.PackParameterOf(declared) is { } pack ? pack : target.To;

        if(OwnedTypes.Unwrapped(from) is ConcreteType && OwnedTypes.Unwrapped(to) is AbstractType
            && ConversionClassifier.Classify(from, to, context.Model.TypeInterner) == ConversionKind.None)
        {
            return null;
        }

        return Refuses(from, to, clones, context.Model.TypeInterner)
            ? new HandOut(ProgramAnalysisDiagnostics.OwnedValueShared, target.Value, from, to, at, target.About)
            : null;
    }

    private static bool RefusedElsewhere(ValueTarget target, CloneDerivation clones)
    {
        return target.Destination switch
        {
            Parameter parameter => DeclarationTiers.Refuses(Declared(target.Callee, parameter), target.Callee?.SourceDeclaration ?? target.Callee, clones),
            LocalVariable local => local.WrittenOwnership != OwnershipKind.Unrestricted && !OwnedTypes.IsOwnedType(local.Type, clones),
            Field field => OwnedFieldTypes.RefusedAtDeclaration(field, clones),
            _ => false,
        };
    }

    internal static HashSet<Expression> Captured(IEnumerable<object> nodes, AnalysisContext context)
    {
        var captured = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var tiers = new ThisTiers();

        foreach(var node in nodes)
        {
            if(Closure(node, tiers) is not var (own, inside, every, admitted))
            {
                continue;
            }

            captured.UnionWith(inside.OfType<LocalReferenceExpression>().Where(reference => !own.Contains(reference.Local) && !admitted.Contains(reference)
                && EscapeAnalyzer.Refused(reference.Local, every)));

            if(node is not LocalFunctionStatement && context.OwnerOf(node) is { } owner && OwnedTypes.IsOwnedValue(owner, context.Model.Clones))
            {
                captured.UnionWith(inside.OfType<Expression>().Where(expression => !admitted.Contains(expression) && (ThisEscapes.ReachesThis(expression, self: null)
                    || expression is FunctionReferenceExpression { Receiver: null, Method.Modifiers.IsStatic: false })));
            }
        }

        return captured;
    }

    private static (HashSet<LocalVariable> Own, IReadOnlyList<object> Inside, bool Every, IReadOnlySet<object> Admitted)? Closure(object node, ThisTiers tiers)
    {
        if(node is AsyncExpression or AsyncBlockExpression)
        {
            var inside = BodyWalker.DescendantsAndSelf(AsyncUses.Body(node)!).ToList();
            return (Captures.OwnNames([], inside), inside, false, AsyncUses.Admitted((Expression)node, tiers));
        }

        return Captures.Of(node) is var (own, body) ? (own, body, true, new HashSet<object>()) : null;
    }

    private static IEnumerable<ValueTarget> Operands(object node)
    {
        if(!CallArguments.IsOperatorCall(node) || node is IndexExpression || (node is ImplicitConversionExpression { Operator: { } conversion } && OwnedProvenance.Yields(conversion))
            || (node is CastExpression { Operator: { } cast } && OwnedProvenance.Yields(cast)))
        {
            return [];
        }

        Method? callee = node switch
        {
            BinaryExpression binary => binary.Operator,
            UnaryExpression unary => unary.Operator,
            CompoundAssignmentExpression compound => compound.Operator,
            CastExpression explicitCast => explicitCast.Operator,
            ImplicitConversionExpression implicitConversion => implicitConversion.Operator,
            _ => null,
        };

        return (CallArguments.Of(node, OwnedSlots.Clones) ?? []).Select(pair => ValueTarget.Of(pair.Argument, pair.Parameter.Type) with
        {
            Callee = callee,
            Destination = pair.Parameter,
        });
    }

    private static IEnumerable<HandOut> Held(object node, AnalysisContext context, HashSet<Expression> invoked)
    {
        var clones = context.Model.Clones;

        switch(node)
        {
            case AnonymousObjectExpression anonymous:
                foreach(var value in anonymous.Values.Where(value => OwnedTypes.IsOwnedValue(Source(value).Type, clones)))
                {
                    yield return new HandOut(ProgramAnalysisDiagnostics.OwnedValueShared, value, Source(value).Type, anonymous.Type, value.Node, [value]);
                }

                break;

            case InvocationExpression { Method: { } callee } call when !ForeignMembers.Is(callee) && Receiver(call, context) is var (receiver, type)
                && ReceiverRefusal(callee, type, clones, context.Model.TypeInterner) is { } shared:
                yield return new HandOut(ProgramAnalysisDiagnostics.OwnedValueShared, receiver, type, shared, receiver?.Node ?? call.Node, [receiver ?? call]) { OfThis = receiver is null };
                break;

            case ExtensionPropertyAccessExpression { Block.ResolvedReceiverType: { } extended } access
                when !ForeignMembers.Is(access.Property) && OwnedTypes.IsOwnedValue(Source(access.Receiver).Type, clones) && OwnedTypes.Unwrapped(extended) is not (TypeParameter or ErrorType)
                    && !OwnedTypes.IsOwnedType(extended, clones):
                yield return new HandOut(ProgramAnalysisDiagnostics.OwnedValueShared, access.Receiver, Source(access.Receiver).Type, extended, access.Receiver.Node, [access.Receiver]);
                break;

            case FunctionReferenceExpression { Method.Modifiers.IsStatic: false } reference when !invoked.Contains(reference) && Bound(reference, context) is var (receiver, type)
                && OwnedTypes.IsOwnedValue(type, clones):
                yield return new HandOut(ProgramAnalysisDiagnostics.OwnedValueShared, receiver, type, reference.Type, receiver?.Node ?? reference.Node, [receiver ?? reference]) { OfThis = receiver is null };
                break;
        }
    }

    private static (Expression? Receiver, IMistType Type)? Receiver(InvocationExpression call, AnalysisContext context)
    {
        if(ThisTiers.ReceiverOf(call) is { } receiver)
        {
            return (receiver, Source(receiver).Type);
        }

        return call.Method is { Modifiers.IsStatic: false, DeclaringType: not null } && context.OwnerOf(call) is { } owner ? (null, owner) : null;
    }

    private static (Expression? Receiver, IMistType Type)? Bound(FunctionReferenceExpression reference, AnalysisContext context)
    {
        if(reference.Receiver is { } receiver)
        {
            return receiver is TypeReferenceExpression ? null : (receiver, Source(receiver).Type);
        }

        return (reference.Method.DeclaringType is not null || ThisReach.Reaches(reference)) && context.OwnerOf(reference) is { } owner ? (null, owner) : null;
    }

    private static bool Converts(IMistType from, IMistType to, TypeInterner? interner)
    {
        return ConversionClassifier.Classify(from, to, interner) is ConversionKind.Identity or ConversionKind.Implicit or ConversionKind.Explicit;
    }

    private static void Leaves(Expression value, IMistType to, AnalysisContext context, HashSet<Expression> refused)
    {
        if(Source(value) is TupleLiteralExpression literal && ValueTargets.Elements(to) is { } targets && targets.Count == literal.Elements.Count)
        {
            for(var i = 0; i < targets.Count; i++)
            {
                if(Refuses(Source(literal.Elements[i]).Type, targets[i], context.Model.Clones, context.Model.TypeInterner))
                {
                    Leaves(literal.Elements[i], targets[i], context, refused);
                }
            }

            return;
        }

        _ = refused.Add(value);
        refused.UnionWith(OwnershipAnalyzer.Selected(value));
    }

    private static Expression Source(Expression value)
    {
        return value is ImplicitConversionExpression { Operator: null } conversion ? Source(conversion.Operand) : value;
    }

    public static string? Spelled(Expression value)
    {
        return OwnershipFlow.Spelled(Source(value));
    }
}