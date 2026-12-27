using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal sealed class DeclarationAccess(ClosedProgram program)
{
    private readonly ImmutableHashSet<MethodKey> sharedCalls = [.. SeparateBodies(program).SelectMany(member => member.Body.References.Calls)];
    private readonly ImmutableDictionary<(MemberType?, string), bool> copied = CopiedStorage(program);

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

    public FieldLayout Storage(ClosedType type, ClosedField field)
    {
        var member = field.Declaration;
        var access = Member(type.Type, member.Modifiers.Accessibility, copied.ContainsKey((member.DeclaringType, member.Name)));
        var readOnly = (TypeLayout.ReadonlyType(type.Declaration) && !member.Modifiers.IsStatic)
            || (member.Modifiers.IsReadonly && !copied.GetValueOrDefault((member.DeclaringType, member.Name)));
        return new FieldLayout(Limit(access, type.Type, [field.Type]), readOnly);
    }

    private static Accessibility Limit(Accessibility access, IMistType owner, IEnumerable<IMistType> types, bool extension = false)
    {
        if(access is Accessibility.Public or Accessibility.Protected && (extension || ProgramFacts.TypeAccess(owner) == Accessibility.Public)
            && types.Any(type => ProgramFacts.TypeAccess(type) != Accessibility.Public))
        {
            return Accessibility.Internal;
        }

        return access;
    }

    private static ImmutableDictionary<(MemberType?, string), bool> CopiedStorage(ClosedProgram program)
    {
        var seen = ImmutableDictionary.CreateBuilder<(MemberType?, string), bool>();
        void visit(LoweredBlock body, bool custom)
        {
            foreach(var step in StepWalk.Statements(body))
            {
                if(StepWalk.FunctionOf(StepWalk.OperationOf(step)) is { } function)
                {
                    visit(function.Block, custom);
                }

                foreach(var field in StepWalk.Operands(step).OfType<StaticPlace>().Select(place => place.Field).OfType<Field>())
                {
                    if(custom)
                    {
                        _ = seen.TryAdd((field.DeclaringType, field.Name), false);
                    }
                }

                foreach(var place in StepWalk.Operands(step).OfType<MemberPlace>().Where(place => custom || place.Transfer))
                {
                    var key = place.Field is { } field ? (field.DeclaringType, field.Name) : (place.Property!.DeclaringType, place.Property.Name);
                    var writes = step is Store store && store.Target == place && place.Transfer;
                    seen[key] = writes || (seen.TryGetValue(key, out var initialized) && initialized);
                }
            }
        }

        foreach(var member in program.Declarations.SelectMany(type => type.Members))
        {
            visit(member.Body.Block, SeparateBody(member));
        }

        return seen.ToImmutable();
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