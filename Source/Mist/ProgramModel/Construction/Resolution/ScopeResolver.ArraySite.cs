using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    private sealed class ArraySite(ScopeResolver resolver, Scope scope) : IArraySite
    {
        public IArrayTypes Types()
        {
            return resolver;
        }

        public int? Decode(string text)
        {
            return IntegerLiterals.Length(text);
        }

        public IMistType OutOfRange(SizedArrayRankArrayRankSuffixNode rank)
        {
            var integer = WellKnownTypes.Int32;
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.NumericLiteralOutOfRange, rank, null,
                new TextValue(rank.Size.Lexeme), new TypeValue(integer.FullyQualifiedName, integer.Keyword ?? integer.Name));
            return ErrorType.Instance;
        }

        public IMistType MissingArray(SyntaxNode node)
        {
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.UnresolvedType, node, null, new NameValue(WellKnownTypes.Array.FullyQualifiedName));
            return ErrorType.Instance;
        }

        public IReadOnlyList<ITypeParameter>? Slots(IMistType definition)
        {
            return (definition as IHasTypeParameters)?.TypeParametersList;
        }

        public bool IsDependent(ITypeParameter slot)
        {
            return ((TypeParameter)slot).IsDependent;
        }

        public ArrayRankSuffixNode? OwnRank()
        {
            return resolver.returnLength?.Rank;
        }

        public IReadOnlyList<IParameter>? Parameters()
        {
            return resolver.returnLength?.Parameters;
        }

        public IMistType? Slot(QualifiedIdentifierNode name, ITypeParameter slot, IReadOnlyList<IParameter>? parameters)
        {
            return resolver.SlotValue(name, name, (TypeParameter)slot, scope, parameters);
        }

        public IMistType Refinement(QualifiedIdentifierNode name, ITypeParameter slot)
        {
            return resolver.ResolveNamedRefinement(name, (TypeParameter)slot, scope);
        }

        public bool IsParameterLength(IMistType length)
        {
            return length is ParameterValue;
        }

        public void Record(IMistType definition, IMistType element, IMistType length, NamedSizedArrayRankArrayRankSuffixNode rank)
        {
            resolver.context.ProgramModel.ConstructorConstraintClosures.RecordType(definition, [element, length], rank, boundIn: scope);
        }

        public IMistType Lookup(string name, SpreadSingleTypeRefSingleTypeRefNode node)
        {
            return resolver.ResolveNamedType(name, scope, node);
        }

        public void Fail()
        {
            resolver.MarkResolutionFailure();
        }

        public bool IsPackParameter(IMistType type)
        {
            return type is TypeParameter { IsPack: true };
        }

        public bool IsLiftedPack(IMistType type)
        {
            return type is LiftedType { Value: TypePackValue };
        }

        public IMistType WrapSpread(IMistType type)
        {
            return new SpreadType(type);
        }

        public IMistType NotPack(string name, SpreadSingleTypeRefSingleTypeRefNode node)
        {
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.SpreadOperandNotPack, node, null, new NameValue(name));
            return ErrorType.Instance;
        }
    }
}