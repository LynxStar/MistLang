using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed class DeclarationAccess(ClosedProgram program)
{
    private readonly ImmutableHashSet<MethodKey> sharedCalls = [.. SeparateBodies(program).SelectMany(member => member.Body.References.Calls)];
    private readonly ImmutableHashSet<(MemberType?, string)> shared = SharedStorage(program);
    public ImmutableDictionary<Field, string> Transfers { get; } = TransfersOf(program);

    public static Accessibility Type(ClosedType type)
    {
        return type.Enclosing is not null ? Member(type.Enclosing, ProgramFacts.DeclaredAccess(type.Declaration))
            : ProgramFacts.TypeAccess(type.Type);
    }

    public static Accessibility Member(IMistType owner, Accessibility access, bool shared = false)
    {
        if((access == Accessibility.Protected && TypeClasses.Declaration(owner) is StructType)
            || (shared && access is Accessibility.Private or Accessibility.Protected))
        {
            return Accessibility.Internal;
        }

        return access;
    }

    public Accessibility Method(ClosedSignature signature)
    {
        var key = signature.Key;
        var access = key.Qualified ? Accessibility.Internal : Member(key.Owner, key.Declaration.Modifiers.Accessibility, sharedCalls.Contains(key));
        return Limit(access, key.Owner, signature.Parameters.Append(signature.Result), key.Declaration.DeclaringBlock is not null);
    }

    public FieldLayout Storage(ClosedType type, ClosedField field, CsType signature)
    {
        var member = field.Declaration;
        var access = Member(type.Type, member.Modifiers.Accessibility, shared.Contains((member.DeclaringType, member.Name)));
        var readOnly = (TypeLayout.ReadonlyType(type.Declaration) && !member.Modifiers.IsStatic) || member.Modifiers.IsReadonly;
        return new FieldLayout(Limit(access, type.Type, [field.Type]), readOnly, signature);
    }

    public static Accessibility Limit(Accessibility access, IMistType owner, IEnumerable<IMistType> types, bool extension = false)
    {
        if(access is Accessibility.Public or Accessibility.Protected && (extension || ProgramFacts.TypeAccess(owner) == Accessibility.Public)
            && types.Any(type => ProgramFacts.TypeAccess(type) != Accessibility.Public))
        {
            return Accessibility.Internal;
        }

        return access;
    }

    internal static IEnumerable<Place> Places(LoweredBlock body)
    {
        foreach(var step in StepWalk.Statements(body))
        {
            if(StepWalk.FunctionOf(StepWalk.OperationOf(step)) is { } function)
            {
                foreach(var captured in Places(function.Block))
                {
                    yield return captured;
                }
            }

            foreach(var place in StepWalk.Operands(step).OfType<Place>())
            {
                yield return place;
            }
        }
    }

    private static ImmutableHashSet<(MemberType?, string)> SharedStorage(ClosedProgram program)
    {
        var seen = ImmutableHashSet.CreateBuilder<(MemberType?, string)>();
        foreach(var place in SeparateBodies(program).SelectMany(member => Places(member.Body.Block)))
        {
            var field = place switch
            {
                StaticPlace item => item.Field,
                MemberPlace { Transfer: false } item => item.Field,
                _ => null,
            };
            if(field is not null)
            {
                _ = seen.Add((field.DeclaringType, field.Name));
            }
        }

        return seen.ToImmutable();
    }

    private static ImmutableDictionary<Field, string> TransfersOf(ClosedProgram program)
    {
        var result = ImmutableDictionary.CreateBuilder<Field, string>();
        foreach(var member in program.Declarations.SelectMany(type => type.Members))
        {
            foreach(var place in Places(member.Body.Block).OfType<MemberPlace>())
            {
                if(place is { Transfer: true, Field: { DeclaringType: ConcreteType owner } field }
                    && TypeClasses.Declaration(member.Signature.Key.Owner) != owner
                    && Member(owner, field.Modifiers.Accessibility) is Accessibility.Private or Accessibility.Protected)
                {
                    result[field] = AccessorLayout.StorageName(owner, "__copy_" + field.Name);
                }
            }
        }

        return result.ToImmutable();
    }

    private static IEnumerable<ClosedMember> SeparateBodies(ClosedProgram program)
    {
        return program.Declarations.SelectMany(type => type.Members)
            .Where(SeparateBody);
    }

    private static bool SeparateBody(ClosedMember member)
    {
        return member.Signature.Key.Declaration is CastOperator { CopiesClone: true } or CastOperator { ClonesThrough: not null }
            or { IsDerivedClone: true };
    }
}