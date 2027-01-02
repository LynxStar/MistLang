using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    private sealed class ArgumentEntities(ScopeResolver resolver, Scope scope, IMistType? definition) : ITypeArgumentEntities
    {
        public IMistType Failure => ErrorType.Instance;

        public bool CompletesStorage => resolver.CompleteProjectionStorage is not null;

        public bool IsUnbracketedPack(ITypeParameter parameter)
        {
            return ((TypeParameter)parameter).PackKind == TypePackKind.Unbracketed;
        }

        public bool IsDependent(ITypeParameter slot)
        {
            return ((TypeParameter)slot).IsDependent;
        }

        public bool IsPack(ITypeParameter slot)
        {
            return ((TypeParameter)slot).IsPack;
        }

        public bool IsProjected(ITypeParameter slot)
        {
            return ((TypeParameter)slot).ProjectedOwnership is not null;
        }

        public IMistType? SlotValue(TypeArgumentNode written, ITypeParameter slot)
        {
            return resolver.SlotValue(written, (TypeParameter)slot, scope);
        }

        public IMistType? Refinement(IMistType argument, ITypeParameter slot)
        {
            return resolver.RefinementArgumentFor(argument, (TypeParameter)slot);
        }

        public IMistType Resolve(TypeReferenceNode written)
        {
            return resolver.Resolve(written, scope);
        }

        public IMistType ResolveSingle(SingleTypeRefNode written)
        {
            return resolver.Resolve(written, scope);
        }

        public IMistType? SpreadOperand(IMistType argument)
        {
            return (argument as SpreadType)?.Operand;
        }

        public IMistType? OptionalInner(IMistType argument)
        {
            return OptionalUnion.InnerType(argument);
        }

        public bool IsSharedRelevant(ITypeParameter parameter)
        {
            return ClassType.IsSharedRelevant(parameter);
        }

        public bool IsOwned(IMistType referent)
        {
            return OwnedDeclarations.IsOwned(referent);
        }

        public IMistType Qualify(IMistType referent, OwnershipKind mode)
        {
            return resolver.Interner.GetOrCreateQualifiedType(referent, mode);
        }

        public IMistType Unite(IReadOnlyList<IMistType> alternatives)
        {
            return resolver.Interner.GetOrCreateUnionType(alternatives);
        }

        public void CompleteStorage(IConcreteType declaration)
        {
            resolver.CompleteProjectionStorage?.Invoke((ConcreteType)declaration);
        }

        public IEnumerable<IMistType> StoredTypes(IConcreteType declaration)
        {
            return InstanceStorage.Of((ConcreteType)declaration).Select(stored => stored.Type);
        }

        public IMistType LiftSigned(long value)
        {
            return resolver.LiftInt(value);
        }

        public IMistType LiftUnsigned(ulong value)
        {
            return resolver.Interner.LiftLiteral(resolver.LookupWellKnown(WellKnownTypes.Int32), value);
        }

        public IMistType LiftBoolean(bool value)
        {
            return resolver.Interner.LiftLiteral(resolver.LookupWellKnown(WellKnownTypes.Boolean), value);
        }

        public IMistType LiftCharacter(string lexeme)
        {
            return resolver.Interner.LiftLiteral(resolver.LookupWellKnown(WellKnownTypes.Char), CharacterLiterals.Decode(lexeme));
        }

        public IMistType LiftPack(IReadOnlyList<IMistType> elements)
        {
            return resolver.Interner.LiftPack(
                resolver.ConstructArray(resolver.LookupWellKnown(WellKnownTypes.Type), length: null), new TypePackValue(elements));
        }

        public void RefuseBorrowed(TypeArgumentNode written)
        {
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.BorrowedElementPosition, written, null);
        }

        public void RefuseOwned(QualifiedAlternativeNode written)
        {
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.InvalidDisciplineProjection, written, null,
                new TextValue("an owned argument must supply an owning element to a projected slot or array"));
        }

        public void RefuseRange(TypeArgumentNode written, string spelling, bool isSigned)
        {
            var widest = isSigned ? WellKnownTypes.Int64 : WellKnownTypes.UInt64;
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.NumericLiteralOutOfRange, written, null,
                new TextValue(spelling), new TypeValue(widest.FullyQualifiedName, widest.Keyword ?? widest.Name));
        }

        public void RefuseSpread(SyntaxNode written, IMistType operand)
        {
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.SpreadNonPackArgument, written, null,
                new NameValue(operand.Name), new NameValue(MistType.StripArity(definition!.Name)));
        }

        public void RefuseForm(TypeArgumentNode written)
        {
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.UnknownTypeRefNode, written, null, new NameValue(written.GetType().Name));
        }
    }
}