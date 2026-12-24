using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    /// <summary>
    /// The views that <c>var</c> patterns bind from a copied base. A declared local spells a view <c>dynamic</c> beside the one generic
    /// too, while a pattern takes the type C# gives the value, which there is the nominal closing. A pattern that opens a union names the
    /// union's own members inside a C# pattern, and C# finds none on a <c>dynamic</c> value when it compiles.
    /// </summary>
    private sealed class BoundViews
    {
        private readonly Func<MistType?, bool> isCopied;

        private readonly HashSet<LocalVariable> bound = [];

        public BoundViews(Func<MistType?, bool> isCopied, IEnumerable<object> bodies)
        {
            this.isCopied = isCopied;

            foreach(var node in bodies.SelectMany(BodyWalker.DescendantsAndSelf))
            {
                if(node is IsPatternExpression test)
                {
                    Bind(test.Pattern, test.Scrutinee);
                }
                else if(node is SwitchExpression choice)
                {
                    choice.Arms.ToList().ForEach(arm => Bind(arm.Pattern, choice.Scrutinee));
                }
            }
        }

        public bool Read(Expression value)
        {
            return BodyWalker.DescendantsAndSelf(value).OfType<Expression>().Any(IsRead);
        }

        public bool Holds(Expression value)
        {
            return value is LocalReferenceExpression { Local: var local } && bound.Contains(local);
        }

        public bool OpensUnion(object node)
        {
            return node switch
            {
                IsPatternExpression test => BodyEmitter.PatternConstituent(test.Pattern) is null && OpensUnion(test.Pattern, test.Scrutinee, isElement: false),
                SwitchExpression choice => choice.Arms.Any(arm => OpensUnion(arm.Pattern, choice.Scrutinee, isElement: false)),
                _ => false,
            };
        }

        private bool OpensUnion(Pattern pattern, Expression scrutinee, bool isElement)
        {
            return pattern switch
            {
                TuplePattern tuple when Operands.Unwrapped(scrutinee) is TupleLiteralExpression literal => tuple.Elements.Zip(literal.Elements).Any(each => OpensUnion(each.First, each.Second, isElement: true)),
                NegatedPattern or ConjunctionPattern or DisjunctionPattern when Operands.Unwrapped(scrutinee) is TupleLiteralExpression => Parts(pattern).Any(part => OpensUnion(part, scrutinee, isElement)),
                _ => Read(scrutinee) && OpensUnion(pattern, scrutinee.Type, isElement),
            };
        }

        private static bool OpensUnion(Pattern pattern, IMistType subject, bool isElement)
        {
            var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(subject));
            return pattern is not CatchAllPattern && ((closed is UnionType && !OptionalUnion.IsOptional(closed) && (isElement || TypeParameterOccurrences.BearsUnknown(closed)))
                || (pattern is TuplePattern tuple && tuple.Elements.Zip(TypeNameEmitter.TupleSlots(closed) ?? []).Any(each => OpensUnion(each.First, each.Second, isElement: true)))
                || (pattern is NegatedPattern or ConjunctionPattern or DisjunctionPattern && Parts(pattern).Any(part => OpensUnion(part, subject, isElement))));
        }

        private static IEnumerable<Pattern> Parts(Pattern pattern)
        {
            return BodyWalker.ChildrenOf(pattern).OfType<Pattern>();
        }

        private bool IsRead(Expression read)
        {
            return Holds(read) || (CopiedBodies.Member(read) is var (owner, _) && isCopied(owner) && DynamicOperands.Spells(read.Type));
        }

        private void Bind(Pattern pattern, Expression scrutinee)
        {
            if(pattern is TuplePattern tuple && Operands.Unwrapped(scrutinee) is TupleLiteralExpression literal && literal.Elements.Count == tuple.Elements.Count)
            {
                tuple.Elements.Zip(literal.Elements).ToList().ForEach(each => Bind(each.First, each.Second));
                return;
            }

            Bind(pattern, Read(scrutinee));
        }

        private void Bind(Pattern pattern, bool isRead)
        {
            if(isRead && pattern is CatchAllPattern { Binding: { } binding } && TypeParameterOccurrences.BearsUnknown(TypeNameEmitter.Closed(binding.Type)))
            {
                _ = bound.Add(binding);
            }

            foreach(var part in BodyWalker.ChildrenOf(pattern))
            {
                if(part is PropertySubpattern member)
                {
                    Bind(member.Pattern, isRead || isCopied(DeclaringType(member.Member)));
                }
                else if(part is Pattern nested)
                {
                    Bind(nested, isRead);
                }
            }
        }

        private static MistType? DeclaringType(LookupResult member)
        {
            return member switch
            {
                FieldResult field => field.Field?.DeclaringType,
                PropertyResult property => property.Property?.DeclaringType,
                _ => null,
            };
        }
    }
}