using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class SlotBases
{
    /// <summary>
    /// The declarations a written union holds at a closing of <c>unknown</c>. The union's carrier names each
    /// constituent in its entries and tests, where C# does not take <c>dynamic</c>, so the declaration needs its base
    /// even where no expression has the closing's own type. A union only a substitution interned names no carrier in
    /// the emitted code, so the types are read where the program writes them and not off the interner.
    /// </summary>
    private sealed class HeldInCarriers(ProgramModelClass model)
    {
        private readonly HashSet<IMistType> seen = new(ReferenceEqualityComparer.Instance);
        private readonly bool any = model.TypeInterner.UnionTypes.Any(union => Held(union).Any());

        public IEnumerable<MemberType> InSignatures()
        {
            return any ? SlotRoutes.Signatures(model).SelectMany(In) : [];
        }

        public IEnumerable<MemberType> At(object node)
        {
            return !any ? [] : node switch
            {
                Expression { Type: { } type } => In(type),
                LocalDeclarationStatement declaration => In(declaration.Local.Type),
                ForEachStatement loop => In(loop.Variable.Type),
                TupleDeconstructionStatement tuple => tuple.Targets.SelectMany(target => In(target.Type)),
                LocalFunctionStatement { Function: var function } => MethodEmitter.SignatureTypes(function).SelectMany(In),
                Pattern { NarrowedType: { } narrowed } => In(narrowed),
                _ => [],
            };
        }

        private IEnumerable<MemberType> In(IMistType type)
        {
            if(!seen.Add(type))
            {
                return [];
            }

            var held = type is UnionType union ? Held(union) : [];
            var parts = type is TypeAlias { AliasedType: { } aliased } ? [aliased] : CarrierVisibility.Parts(type);
            return held.Concat(parts.SelectMany(In));
        }

        private static IEnumerable<MemberType> Held(UnionType union)
        {
            return OptionalUnion.IsOptional(union)
                ? []
                : union.Constituents.Select(Asked).Where(closing => closing is not null)
                    .Select(closing => (MemberType)closing!.Definition).Where(definition => !IsRouted(definition));
        }
    }
}