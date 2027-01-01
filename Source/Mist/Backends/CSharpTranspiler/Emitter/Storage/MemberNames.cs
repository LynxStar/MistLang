using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal static class MemberNames
{
    public static ImmutableDictionary<MethodKey, CsSignature> Assign(ClosedProgram program,
        ImmutableDictionary<MethodKey, CsSignature> signatures,
        IReadOnlyDictionary<IMistType, ImmutableDictionary<MethodKey, OperatorLayout>> operators)
    {
        var names = signatures.ToBuilder();
        foreach(var type in program.Declarations)
        {
            var keys = type.Members.Select(item => item.Signature.Key).Concat(type.Bodyless.Select(item => item.Signature.Key))
                .Where(key => key.Declaration is not Constructor && signatures[key] is { External: false, Form: MemberForm.Method or MemberForm.SetterHelper }).Distinct().ToArray();
            if(keys.Length == 0)
            {
                continue;
            }

            var reserved = type.Fields.Select(field => field.Declaration.Name).ToHashSet(StringComparer.Ordinal);
            if(type.Declaration is MemberType owner && !type.Companion && (!type.IsView || type.InstantiatedView))
            {
                reserved.UnionWith(owner.NestedTypes.Select(child => child.Name));
                reserved.UnionWith(owner.PropertiesList.Where(property => property.ImplementedClosing is null).Select(property => property.Name));
                reserved.UnionWith(owner.PropertiesList.Where(property => property.HasBackingStorage).Select(property => AccessorLayout.BackingName(property, type.Type)));
            }

            Allocate(keys, reserved, names, operators[type.Type]);
            foreach(var member in type.Members)
            {
                var key = member.Signature.Key;
                if(names[key].SharedReader is { } shared)
                {
                    names[key] = names[key] with { Name = names[shared].Name };
                }
            }
        }

        var exchanges = program.Supplied.Select(item => item.Key).Where(key => signatures[key].ExchangeBridge);
        Allocate(exchanges, ["gate"], names, ImmutableDictionary<MethodKey, OperatorLayout>.Empty);
        return names.ToImmutable();
    }

    private static void Allocate(IEnumerable<MethodKey> keys, HashSet<string> reserved,
        ImmutableDictionary<MethodKey, CsSignature>.Builder names, ImmutableDictionary<MethodKey, OperatorLayout> operators)
    {
        var ordered = keys.OrderBy(Generated).ThenBy(key => key.DeclarationOrder)
            .ThenBy(key => key.Contract is null ? "" : ClosingNames.Describe(key.Contract), StringComparer.Ordinal)
            .ThenBy(key => string.Join(",", key.Arguments.Select(ClosingNames.Describe)), StringComparer.Ordinal)
            .ThenBy(key => string.Join(",", key.Retained), StringComparer.Ordinal).ToArray();
        var taken = ordered.Select(key => names[key].Name).Concat(reserved).ToHashSet(StringComparer.Ordinal);
        var assigned = new List<MethodKey>();
        string suffix(string stem)
        {
            var number = 1;
            while(!taken.Add($"{stem}__{number}"))
            {
                number++;
            }

            return $"{stem}__{number}";
        }

        foreach(var key in ordered)
        {
            var signature = names[key];
            var stem = signature.Name;
            var property = key.Declaration is MemberBody { Origin: Property };
            var collision = reserved.Contains(stem) || (signature.Owner is CsNamed owner && owner.Name == stem)
                || operators.Keys.Any(other => other.Declaration is Operator op && op.Name == stem
                    && !(op.IsUnary && op.Symbol is "+" or "-") && Representation.SameParameters(names[other].Parameters, signature.Parameters))
                || assigned.Any(other => names[other].Name == stem && (property || other.Declaration is MemberBody { Origin: Property }
                    || (Representation.SameParameters(names[other].Parameters, signature.Parameters)
                        && other.Declaration.ParametersList.Select(p => p.Modifier.IsRef).SequenceEqual(key.Declaration.ParametersList.Select(p => p.Modifier.IsRef)))));
            if(collision)
            {
                signature = signature with { Name = suffix(stem) };
            }

            names[key] = signature.External ? signature : PackedValueLayout.ReserveOverrides(key, signature, suffix);
            assigned.Add(key);
        }
    }

    private static bool Generated(MethodKey key)
    {
        return key.Declaration.DeclaringType != TypeClasses.Declaration(key.Owner) || key.Qualified
            || !key.Retained.IsEmpty || !key.Arguments.IsEmpty || key.Declaration is Operator or CastOperator
            or MemberBody { Origin: Field or TypeParameter or DefaultValueEntry or PropertyAccessor or MemberType or Indexer };
    }
}