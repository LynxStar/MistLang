using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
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
    /// too, while a pattern takes the type C# gives the value, which there is the nominal closing.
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