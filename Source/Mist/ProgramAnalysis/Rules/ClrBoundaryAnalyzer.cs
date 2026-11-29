using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Reports what <see cref="ClrBoundary"/> refuses at each place an owned value meets .NET: an obligation moved into
/// a .NET parameter or setter, a .NET member run on an owned receiver or formatting one, a .NET result of an owned
/// value type, and a Mist member answering a .NET slot at a tier .NET cannot give.
/// </summary>
internal sealed class ClrBoundaryAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;
        var tiers = new ThisTiers();

        var chains = context.Types.OfType<ConcreteType>().SelectMany(type => type.ConstructorsList)
            .Where(constructor => constructor.DeclarationNode is { } declared && context.IsInSource(declared))
            .SelectMany(constructor => ClrBoundary.ChainObligations(constructor, clones));

        foreach(var obligation in ClrBoundary.Obligations(context.Nodes, clones).Concat(chains))
        {
            context.Report(
                ProgramAnalysisDiagnostics.ObligationPassedToClr, obligation.Value.Node, [obligation.Value], new NameValue(Shown(obligation.Value)),
                new EnumValue(obligation.Discipline.ToString().ToLowerInvariant()), DiagnosticSnapshot.Type(obligation.Type), new NameValue(obligation.Parameter),
                new NameValue(obligation.Member));
        }

        var captured = HandOuts.Captured(context.Nodes, context);

        foreach(var node in context.Nodes)
        {
            Receiver(context, node, clones, captured);
            Formatted(context, node, clones, tiers);
            Result(context, node, clones);
        }

        foreach(var type in context.Types.OfType<ConcreteType>())
        {
            Callbacks(context, type, clones, tiers);
        }
    }

    private static void Receiver(AnalysisContext context, object node, CloneDerivation clones, HashSet<Expression> captured)
    {
        var (member, receiver, at) = node switch
        {
            InvocationExpression { Method: { Modifiers.IsStatic: false } method } call => (method, ReceiverOf(call), call.Node),
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false } property } } access => (property, access.Receiver, access.Node),
            IndexExpression { Indexer: { } indexer } index => (indexer, index.Receiver, index.Node),
            ExtensionPropertyAccessExpression extension => (extension.Property, extension.Receiver, extension.Node),
            ForEachStatement { GetEnumerator: { } enumerator } loop => (enumerator, loop.Collection, loop.Collection.Node),
            _ => ((object?)null, (Expression?)null, (SyntaxNode?)null),
        };

        if(member is null || at is null || (receiver is not null && (captured.Contains(receiver) || OwnershipAnalyzer.Selected(receiver).Any(captured.Contains))))
        {
            return;
        }

        var type = receiver is null ? context.OwnerOf(node) : Source(receiver).Type;

        if(type is not null && ClrBoundary.ReceiverRefused(member, type, clones) && !DeclarationTiers.InheritsThroughRefusedBase(type, member, clones))
        {
            context.Report(
                ProgramAnalysisDiagnostics.ClrMemberOnOwnedValue, receiver?.Node ?? at, receiver is null ? [] : [receiver],
                new NameValue(Name(member)), new NameValue(receiver is null ? "'this'" : Shown(receiver)), DiagnosticSnapshot.Type(type), new TextValue(Remedy(type, formatting: false, member: Name(member))));
        }
    }

    internal static string Remedy(IMistType type, bool formatting, bool interpolated = false, string? member = null)
    {
        var owned = UnionMembers.Of(type)?.Where(OwnedSlots.IsOwnedValue).ToList() ?? [];
        var name = string.Join("' or '", (owned.Count == 0 ? new List<IMistType> { type } : owned).Select(TypeDisplay.Mist));
        var formatter = $"'System.IFormattable' implemented on '{name}' by a Mist 'ToString(string format, System.IFormatProvider provider)' that reads 'this'";
        if(owned.Count > 0)
        {
            return Narrowed(owned, formatting, interpolated, member, formatter);
        }

        var mistText = formatting && DeclaresMist(type, "ToString", parameterless: true);
        return (OwnedTypes.Unwrapped(type) is TypeParameter, formatting, interpolated) switch
        {
            (true, false, _) => $"Constrain '{name}' to an abstract type that declares a Mist member doing this, and call that member instead.",
            (true, true, _) => $"Constrain '{name}' to an abstract type that declares a Mist member giving the text, and format what that member returns.",
            (false, true, true) when mistText => $"Call its Mist 'ToString()' in the hole instead, or have {formatter}.",
            (false, true, false) when mistText => $"Concatenate what its Mist 'ToString()' returns instead, or interpolate the value with {formatter}.",
            (false, true, true) => $"Format the fields you need, or have {formatter}.",
            (false, true, false) => $"Concatenate the fields you need, or interpolate the value instead, with {formatter}.",
            _ => $"Declare a Mist member on '{name}' that does this instead.",
        };
    }

    private static string Narrowed(List<IMistType> owned, bool formatting, bool interpolated, string? member, string formatter)
    {
        var called = formatting ? "ToString" : member is null or "this[]" ? null : member;
        var shown = called is null ? "member" : $"'{called}'";
        var patterns = string.Join(" or ", owned.Select(constituent => $"'is {TypeDisplay.Mist(constituent)} x'"));
        var constrain = owned.Where(constituent => OwnedTypes.Unwrapped(constituent) is TypeParameter).Select(TypeDisplay.Mist).ToList();
        var lacking = owned.Where(constituent => OwnedTypes.Unwrapped(constituent) is not TypeParameter && (called is null || !DeclaresMist(constituent, called, formatting)))
            .Select(TypeDisplay.Mist).ToList();
        var first = new List<string>();
        if(constrain.Count > 0)
        {
            first.Add($"constrain '{string.Join("' and '", constrain)}' to an abstract type that declares a Mist {shown}");
        }

        if(lacking.Count > 0 && !(formatting && lacking.Count == owned.Count))
        {
            first.Add($"declare a Mist {shown} on '{string.Join("' and '", lacking)}'");
        }

        var narrow = $"{(first.Count == 0 ? "" : $"{string.Join(" and ", first)}, then ")}narrow it with {patterns}";
        return DeclarationTiers.Capitalised((formatting, interpolated) switch
        {
            (true, _) when lacking.Count == owned.Count => $"{narrow} and {(interpolated ? "format" : "concatenate")} the fields of x you need, or {(interpolated ? "have" : "interpolate the value instead, with")} {formatter}.",
            (true, true) => $"{narrow} and call the Mist 'ToString()' of x in the hole instead, or have {formatter}.",
            (true, false) => $"{narrow} and concatenate what the Mist 'ToString()' of x returns instead, or interpolate the value with {formatter}.",
            _ => $"{narrow} and call the Mist {shown} on x instead.",
        });
    }

    private static bool DeclaresMist(IMistType type, string member, bool parameterless)
    {
        var visited = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        for(var current = Definition(OwnedTypes.Unwrapped(type)) as ConcreteType; current is not null && visited.Add(current); current = current.BaseType is { } next ? Definition(next) as ConcreteType : null)
        {
            if(current.MethodsList.Any(method => method.Name == member && method is { Modifiers.IsStatic: false } && (!parameterless || method.ParametersList.Count == 0) && !ForeignMembers.Is(method))
                || (!parameterless && current.PropertiesList.Any(property => property.Name == member && !property.Modifiers.IsStatic && !ForeignMembers.Is(property))))
            {
                return true;
            }
        }

        return false;
    }

    private static Expression? ReceiverOf(InvocationExpression call)
    {
        if(ThisTiers.ReceiverOf(call) is { } receiver)
        {
            return receiver is TypeReferenceExpression ? null : receiver;
        }

        return null;
    }

    private static void Formatted(AnalysisContext context, object node, CloneDerivation clones, ThisTiers tiers)
    {
        var interpolated = node is InterpolatedStringExpression;

        foreach(var hole in FormattingCallbacks.Sites(node))
        {
            var type = Source(hole).Type;

            if(ClrBoundary.FormatRefused(type, interpolated, clones, tiers, context.Model.TypeInterner))
            {
                if(ClrBoundary.MistFormatter(type, interpolated, clones, context.Model.TypeInterner) is var (formatter, owner))
                {
                    if(ClrBoundary.CallbackFault(formatter, owner, clones, tiers) is null)
                    {
                        context.Report(
                            ProgramAnalysisDiagnostics.ThisTierMismatch, hole.Node, [hole], new EnumValue("call"), new NameValue(formatter.Name),
                            new EnumValue(ThisTiers.Display(tiers.Required(formatter))),
                            new TextValue($"an interpolation, which lends {(HandOuts.Spelled(hole) is { } spelled ? $"'{spelled}'" : "the formatted value")} to .NET formatting,"),
                            new EnumValue(ThisTiers.Display(ThisTier.Frozen)));
                    }

                    continue;
                }

                context.Report(
                    ProgramAnalysisDiagnostics.ClrMemberOnOwnedValue, hole.Node, [hole],
                    new NameValue(interpolated && ClrCallbacks.Implements(OwnedTypes.Unwrapped(type), "System.ISpanFormattable") ? "TryFormat" : "ToString"),
                    new NameValue(Shown(hole)), DiagnosticSnapshot.Type(type), new TextValue(Remedy(type, formatting: true, interpolated)));
            }
        }
    }

    private static void Result(AnalysisContext context, object node, CloneDerivation clones)
    {
        var (member, result, at) = node switch
        {
            InvocationExpression { Method: { } method } call => (method, call.Type, call),
            NewExpression { Constructor: { } constructor } creation => (constructor, creation.Type, creation),
            CastExpression { Operator: { } conversion } cast => (conversion, cast.Type, cast),
            ImplicitConversionExpression { Operator: { } conversion } converted => (conversion, converted.Type, converted),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } access when context.DirectionOf(access) != AccessDirection.Write
                => (property, access.Type, access),
            MemberAccessExpression { Member: FieldResult { Field: var field } } access when context.DirectionOf(access) != AccessDirection.Write
                => (field, access.Type, access),
            IndexExpression { Indexer: { } indexer } index when context.DirectionOf(index) != AccessDirection.Write => (indexer, index.Type, index),
            _ => ((object?)null, (IMistType?)null, (Expression?)null),
        };

        if(member is not null && result is not null && at is not null && ClrBoundary.ResultRefused(member, result, clones)
            && (OwnedTypes.IsOwnedValue(result, clones) || !(CallArguments.Of(node, clones) ?? []).Any(pair => ClrBoundary.RefusedResult(pair.Argument, clones))))
        {
            context.Report(ProgramAnalysisDiagnostics.ClrResultUnproven, at.Node, [at], new NameValue(Name(member)), DiagnosticSnapshot.Type(result));
        }

        foreach(var pair in CallArguments.Of(node, clones) ?? [])
        {
            if(pair.Taken.Direction == ByRefDirection.Out && CallArguments.Callee(node) is { } callee
                && ClrBoundary.ResultRefused(callee, pair.Argument.Type, clones)
                && TierAnalyzer.PassedByBareRef(pair.Argument, pair.Parameter.Modifier, clones, context.RootOf(pair.Argument)) is null)
            {
                context.Report(ProgramAnalysisDiagnostics.ClrResultUnproven, pair.Argument.Node, [pair.Argument], new NameValue(callee.Name), DiagnosticSnapshot.Type(pair.Argument.Type));
            }
        }

        if(node is ForEachStatement { Current: { } current } loop && ClrBoundary.RefusedElement(loop, clones))
        {
            context.Report(ProgramAnalysisDiagnostics.ClrResultUnproven, loop.Collection.Node, [loop.Collection], new NameValue(current.Name), DiagnosticSnapshot.Type(loop.Variable.Type));
        }
    }

    private static void Callbacks(AnalysisContext context, ConcreteType type, CloneDerivation clones, ThisTiers tiers)
    {
        var abstracts = type.BaseAbstractTypes.Cast<IMistType>().Concat(type.ConformancesList.Select(conformance => conformance.AbstractType));
        var judged = new HashSet<Method>(ReferenceEqualityComparer.Instance);

        foreach(var slot in Reached(abstracts).SelectMany(abstraction => abstraction.MethodsList))
        {
            if(slot.Modifiers.IsStatic || !ForeignMembers.Is(slot) || ClrCallbacks.Answering(type, slot.Name, slot.ParametersList.Count) is not { } filler
                || ForeignMembers.Is(filler) || !judged.Add(filler))
            {
                continue;
            }

            if(ClrBoundary.CallbackFault(filler, type, clones, tiers) is { } reason && filler.DeclarationNode is { } at)
            {
                context.Report(ProgramAnalysisDiagnostics.ClrCallbackTier, at, [], new NameValue(filler.Name), new NameValue(slot.Name), new NameValue(reason));
            }
        }
    }

    private static IEnumerable<AbstractType> Reached(IEnumerable<IMistType> abstracts)
    {
        var visited = new HashSet<AbstractType>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<IMistType>(abstracts);

        while(pending.TryPop(out var next))
        {
            if(Definition(next) is AbstractType definition && visited.Add(definition))
            {
                yield return definition;

                foreach(var inherited in definition.BaseAbstractTypes)
                {
                    pending.Push(inherited);
                }
            }
        }
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static string Name(object member)
    {
        return member switch
        {
            Method method => method.Name,
            Property property => property.Name,
            Field field => field.Name,
            _ => "this[]",
        };
    }

    private static string Shown(Expression value)
    {
        return HandOuts.Spelled(value) is { } path ? $"'{path}'" : "this value";
    }

    private static Expression Source(Expression value)
    {
        return value is ImplicitConversionExpression { Operator: null } conversion ? Source(conversion.Operand) : value;
    }
}