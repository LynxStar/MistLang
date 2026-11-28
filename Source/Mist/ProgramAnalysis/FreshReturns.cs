using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Whether a value is Fresh (ownership-v3 glossary): created by the expression, or held by a local that holds only
/// such values and gave none of them to anything else. A call is Fresh when every return of the member it reaches
/// is, read as a summary of that member like a lifted return type, so no call graph is walked from the caller; a
/// member met again while it is still being judged is assumed Fresh, and what was settled on that assumption is
/// withdrawn if it fails. A slot is never summarized by its default body, since a conformer may answer it.
/// </summary>
internal sealed class FreshReturns(CloneDerivation clones)
{
    private readonly CloneDerivation clones = clones;
    private readonly Dictionary<object, bool> settled = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> pending = new(ReferenceEqualityComparer.Instance);
    private readonly List<object> provisional = [];

    public static bool Judged(Method method, CloneDerivation clones)
    {
        if(method is CastOperator || method.Body is null || method.Modifiers.IsStatic)
        {
            return false;
        }

        var host = method.DeclaringBlock?.ResolvedReceiverType ?? method.DeclaringType;

        if(host is null || OwnedTypes.IsOwnedType(host, clones))
        {
            return false;
        }

        return CloneCalls.IsClone(method) || (method.DeclaringType is ConcreteType concrete && concrete.ConformancesList
            .SelectMany(conformance => conformance.Mappings).OfType<MethodMapping>()
            .Any(mapping => ReferenceEquals(mapping.Source, method) && CloneCalls.IsSlot(mapping.Target)));
    }

    public IEnumerable<(Expression Value, string Reason)> Unfresh(Method method)
    {
        var judgment = new Judgment(this, method.Body!, method);

        foreach(var value in Returns(method.Body!))
        {
            if(judgment.Why(value) is { } reason)
            {
                yield return (value, reason);
            }
        }
    }

    public bool EveryReturnFresh(object member)
    {
        member = member is Method { SourceDeclaration: { } declaration } ? declaration : member;

        if(settled.TryGetValue(member, out var known))
        {
            return known;
        }

        if(!pending.Add(member))
        {
            return true;
        }

        var mark = provisional.Count;

        try
        {
            var fresh = Summarize(member);

            if(fresh)
            {
                provisional.Add(member);
            }
            else
            {
                for(var i = mark; i < provisional.Count; i++)
                {
                    _ = settled.Remove(provisional[i]);
                }

                provisional.RemoveRange(mark, provisional.Count - mark);
            }

            settled[member] = fresh;
            return fresh;
        }
        finally
        {
            _ = pending.Remove(member);
        }
    }

    private bool Summarize(object member)
    {
        switch(member)
        {
            case Method { Body: { } body, Modifiers: { IsAsync: false, IsRef: false, IsClrProjected: false, IsIntrinsic: false } } method
                when method.DeclaringType is not AbstractType:
                var judged = new Judgment(this, body, method);
                return Returns(body).All(value => judged.Why(value) is null);

            case PropertyAccessor { IsAuto: false, Body: { } block } accessor:
                var reading = new Judgment(this, block, null);
                return accessor.OwnModifiers?.IsRef != true && Returns(block).All(value => reading.Why(value) is null);

            case PropertyAccessor { IsAuto: false, ExpressionBody: { } expression }:
                return new Judgment(this, expression, null).Why(expression) is null;

            default:
                return false;
        }
    }

    private static IEnumerable<Expression> Returns(object node)
    {
        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            if(child is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)
            {
                continue;
            }

            if(child is ReturnStatement { Value: { } value })
            {
                yield return value;
            }

            foreach(var nested in Returns(child))
            {
                yield return nested;
            }
        }
    }

    private sealed class Judgment
    {
        private readonly FreshReturns summaries;
        private readonly Origins origins;
        private readonly HashSet<LocalVariable> fresh = new(ReferenceEqualityComparer.Instance);
        private readonly LocalVariable? receiver;

        public Judgment(FreshReturns summaries, object root, Method? member)
        {
            this.summaries = summaries;
            receiver = member?.DeclaringBlock?.Receiver;
            origins = new Origins(root, member, ScopeKind.Readonly);

            foreach(var local in BodyWalker.DescendantsAndSelf(root).OfType<LocalReferenceExpression>().Select(reference => reference.Local).Distinct())
            {
                if(!local.IsRef && !origins.IsAliased(local) && !origins.Escapes(local)
                    && (origins.ValuesOf(local) is { Count: > 0 } || origins.ScrutineeOf(local) is not null))
                {
                    _ = fresh.Add(local);
                }
            }

            for(var changed = true; changed;)
            {
                changed = false;

                foreach(var local in fresh.ToList())
                {
                    var values = origins.ValuesOf(local) ?? [origins.ScrutineeOf(local)!];

                    if(!values.All(Fresh))
                    {
                        _ = fresh.Remove(local);
                        changed = true;
                    }
                }
            }
        }

        public string? Why(Expression value)
        {
            return Fresh(value) ? null : OwnershipAnalyzer.Unwrapped(value) switch
            {
                ThisExpression => "'this' is the receiver, which the caller still holds",
                LocalReferenceExpression { Local: var self } when ReferenceEquals(self, receiver) => $"'{self.Name}' is the receiver, which the caller still holds",
                LocalReferenceExpression { Local: { Parameter: not null } parameter } => $"parameter '{parameter.Name}' holds a value the caller gave",
                LocalReferenceExpression { Local: var local } => $"local '{local.Name}' holds a value that is not fresh, or that something else was given",
                FieldReferenceExpression field => $"field '{field.Field.Name}' is storage other references reach",
                MemberAccessExpression { Member: FieldResult found } => $"field '{found.Field.Name}' is storage other references reach",
                MemberAccessExpression { Member: PropertyResult found } => $"'{found.Property.Name}' is not shown to return a fresh value at every return",
                PropertyReferenceExpression property => $"'{property.Property.Name}' is not shown to return a fresh value at every return",
                InvocationExpression { Method: { } called } => $"'{called.Name}' is not shown to return a fresh value at every return",
                _ => "it is not a value this body creates",
            };
        }

        private bool Fresh(Expression value)
        {
            if(OwnedTypes.IsCopyable(value.Type, summaries.clones))
            {
                return true;
            }

            return value switch
            {
                NewExpression allocation => (!Origins.IsView(allocation.Type) || OwnedTypes.IsOwnedValue(allocation.Type, summaries.clones)) && (ThisTiers.IsValue(allocation.Type) || !ThisEscapes.Of(allocation)),
                DefaultExpression or ArrayCreationExpression or ArrayLiteralExpression or LiteralExpression or VoidLiteralExpression
                    or InterpolatedStringExpression or AnonymousObjectExpression => true,
                TupleLiteralExpression tuple => tuple.Elements.All(Fresh),
                CloneExpression elided when LocalOwnership.IsElided(elided) => Fresh(elided.Source),
                CloneExpression clone => clone.CopiesOwnedFields || (PurityJudge.CloneOf(clone.Type) is { } called && Calls(called)),
                InvocationExpression { Signature.Modifiers.IsRef: true } => false,
                InvocationExpression { Method: { } called } => Calls(called),
                MemberAccessExpression { Member: PropertyResult { Property: var property } } => Reads(property.Getter, property.Modifiers),
                PropertyReferenceExpression { Property: var property } => Reads(property.Getter, property.Modifiers),
                ExtensionPropertyAccessExpression { Property: var property } => Reads(property.Getter, property.Modifiers),
                IndexExpression { Indexer: { } indexer } => Reads(indexer.Getter, indexer.Modifiers),
                ImplicitConversionExpression { Operator: null } conversion => Fresh(conversion.Operand),
                ImplicitConversionExpression { Operator: { } called } => Converts(called),
                CastExpression { Operator: null } cast => Fresh(cast.Operand),
                CastExpression { Operator: { } called } => Converts(called),
                AsExpression converted => Fresh(converted.Operand),
                BinaryExpression { Operator: { } called } => summaries.EveryReturnFresh(called),
                UnaryExpression { Operator: { } called } => summaries.EveryReturnFresh(called),
                CoalesceExpression coalesce => Fresh(coalesce.Left) && Fresh(coalesce.Right),
                SwitchExpression chosen => chosen.Arms.All(arm => Fresh(arm.Result)),
                LocalReferenceExpression { Local: var local } => fresh.Contains(local),
                _ => false,
            };
        }

        private bool Calls(Method called)
        {
            return CloneCalls.IsTrusted(called) || summaries.EveryReturnFresh(called);
        }

        private bool Reads(PropertyAccessor? getter, MemberModifiers modifiers)
        {
            return getter is not null && !modifiers.IsRef && summaries.EveryReturnFresh(getter);
        }

        private bool Converts(CastOperator conversion)
        {
            return conversion.CopiesClone || conversion.CopiesDerivedClone
                || (conversion.ClonesThrough is { } through ? Calls(through) : summaries.EveryReturnFresh(conversion));
        }
    }
}