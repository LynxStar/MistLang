using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class TypeEmitter
{
    /// <summary>
    /// Narrows a file's declarations to the ones this backend writes, at the boundary where it takes
    /// its input. The model holds every declared kind on purpose, including the ones erased here, so
    /// the filtering belongs to the backend rather than to the model. Not a general question about a
    /// type -- <see cref="Emit"/> is total, and anything walking declarations should call that.
    /// </summary>
    public static bool ProducesDeclaration(DeclaredType type)
    {
        return type is MemberType or EnumType or Newtype && !SuppliedByBackend(type);
    }

    /// <summary>
    /// The declarations whose C# the target already has: an intrinsic type, whose Mist-bodied members
    /// <see cref="IntrinsicMemberEmitter"/> carries elsewhere; Standard.Void (<see cref="VoidStandIn"/>);
    /// and an abstract that is a CLR interface (<see cref="ClrProjection"/>).
    /// </summary>
    private static bool SuppliedByBackend(DeclaredType type)
    {
        return type is ConcreteType { IsIntrinsic: true, CloneSource: null }
            || OptionalUnion.IsVoid(type)
            || (type is AbstractType && ClrProjection.Projects(type));
    }

    private static void EmitNestedTypes(
        MemberType owner, ConstraintClosureMap closures, VariadicUseRegistry uses,
        CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, ILookup<MistType, IReadOnlyList<int>>? nestedWidths)
    {
        UnionCarriers.EmitNested(owner, writer, ref anyEmitted);
        foreach(var nested in owner.NestedTypes.OfType<DeclaredType>())
        {
            MonomorphEmitter.EmitNested(nested, closures, uses, writer, diagnostics, ref anyEmitted, nestedWidths);
        }

        foreach(var instance in UnionSpecialization.RelocatedInScope(owner))
        {
            using var specializing = Specializing(instance);
            EmitDeclaration((MemberType)instance.Definition, closures, uses, writer, diagnostics, ref anyEmitted, nestedWidths);
        }

        foreach(var block in UnionSpecialization.BlocksHeldBy(owner))
        {
            ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref anyEmitted, uses, owner);
        }
    }

    /// <summary>
    /// Total over every declaration kind, and it OWNS the blank line that precedes what it writes --
    /// so a kind that writes nothing leaves no separator behind and no caller has to ask first. A
    /// declaration <see cref="SuppliedByBackend"/> answers for is skipped, and an alias because it
    /// names an existing type and its uses emit as that type.
    /// <para>
    /// The arms that write must agree with <see cref="ProducesDeclaration"/>; the throwing default is
    /// what keeps that agreement honest, failing the first program that declares a kind only one of
    /// them knows.
    /// </para>
    /// </summary>
    public static void Emit(
        DeclaredType type,
        ConstraintClosureMap closures,
        VariadicUseRegistry uses,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        ref bool anyEmitted,
        ILookup<MistType, IReadOnlyList<int>>? nestedWidths = null)
    {
        if(type is MemberType member && UnionSpecialization.Specializes(member))
        {
            foreach(var instance in UnionSpecialization.InstancesInScope(member))
            {
                using var opening = TypeNameEmitter.Opening(UnionSpecialization.OpenedIn(instance));
                using var specializing = Specializing(instance);
                EmitDeclaration(type, closures, uses, writer, diagnostics, ref anyEmitted, nestedWidths);
            }

            foreach(var closing in SlotBases.Separate(member))
            {
                using var substituting = TypeNameEmitter.Substituting(SlotBases.OverOrdinary(closing));
                var access = CarrierVisibility.Restrict(member.Modifiers.Accessibility, closing);
                SlotBaseEmitter.EmitDeclaration(member, CarrierVisibility.Spell(access, UnionSpecialization.GrantsAssemblyAccess(closing), member.DeclaringType, closing), writer, diagnostics);
            }

            if(SlotBases.Separate(member).Count == 0)
            {
                var accessibility = CarrierVisibility.Spell(member.Modifiers.Accessibility, UnionSpecialization.GrantsAssemblyAccess(member), member.DeclaringType, member);
                SlotBaseEmitter.EmitDeclaration(member, accessibility, writer, diagnostics);
            }

            return;
        }

        EmitDeclaration(type, closures, uses, writer, diagnostics, ref anyEmitted, nestedWidths);
    }

    private static void EmitDeclaration(
        DeclaredType type,
        ConstraintClosureMap closures,
        VariadicUseRegistry uses,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        ref bool anyEmitted,
        ILookup<MistType, IReadOnlyList<int>>? nestedWidths)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics, Declarations.NodeOf(type));
        using var emitting = DelegateCeiling.Emitting(Declarations.NodeOf(type), MistType.StripArity(type.Name), DiagnosticSnapshot.Type(type).Identity);

        switch(type)
        {
            case TypeAlias:
                break;

            case DeclaredType when SuppliedByBackend(type):
                break;

            case Newtype newtype:
                SeparateMember(writer, ref anyEmitted);
                NewtypeEmitter.Emit(newtype, writer, diagnostics);
                break;

            case EnumType enumType:
                SeparateMember(writer, ref anyEmitted);
                EnumEmitter.Emit(enumType, writer, diagnostics);
                break;

            case MemberType memberType:
                SeparateMember(writer, ref anyEmitted);
                UnspellableTypeGuard.Report(memberType, diagnostics);
                EmitTypeBody(memberType, closures, uses, writer, diagnostics, nestedWidths);
                break;

            default:
                throw new InvalidOperationException(
                    $"ICE: unexpected DeclaredType kind '{type.GetType().Name}' in TypeEmitter.Emit");
        }
    }
}