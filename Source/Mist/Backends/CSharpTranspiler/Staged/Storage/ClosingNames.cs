using System.Security.Cryptography;
using System.Text;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal sealed class ClosingNames
{
    private const int Limit = 160;
    internal const string Context = "MistContext";
    internal const string Text = "MistText";
    internal const string Patterns = "MistRegexPatterns";
    private readonly HashSet<string> taken;

    public ClosingNames(ClosedProgram program)
    {
        taken = Reserved(program).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Reserved(ClosedProgram program)
    {
        foreach(var item in program.Declarations)
        {
            var declaration = item.Declaration;
            var scope = declaration.NamespaceName;
            while(scope.Length > 0)
            {
                yield return scope;
                var dot = scope.LastIndexOf('.');
                scope = dot < 0 ? "" : scope[..dot];
            }

            if(!Generated(item, program.Entry))
            {
                yield return PathOf(declaration.NamespaceName, declaration.Name);
            }
        }
    }

    private static bool Generated(ClosedType item, MethodKey? entry)
    {
        return item.Companion || item.Type is ConstructedType || item.Declaration.DeclaringType is not null
            || (entry is { Declaration.IsTopLevelProgram: true } && entry.Owner == item.Type);
    }

    public CsNamed Declaration(ClosedType item, MethodKey? entry, CsNamed? parent = null)
    {
        var declaration = item.Declaration;
        if(parent is not null && item.Type is not ConstructedType)
        {
            return new CsNamed(parent.Path, declaration.Name) { Parent = parent };
        }

        if(!Generated(item, entry))
        {
            return new CsNamed(declaration.NamespaceName, declaration.Name);
        }

        var members = declaration switch
        {
            EnumType enumeration => enumeration.MembersList.Select(member => member.Name),
            MemberType owner => owner.MethodsList.Where(method => method is not Constructor).Select(method => method.Name)
                .Concat(owner.PropertiesList.Select(property => property.Name))
                .Concat(item.Fields.Select(field => field.Declaration.Name)),
            _ => [],
        };
        var scope = parent?.Path ?? (item.Companion ? "" : declaration.NamespaceName);
        return Claim(scope, Describe(item.Type) + (item.Companion ? "Members" : ""), members.ToHashSet(StringComparer.Ordinal)) with { Parent = parent };
    }

    public CsNamed Carrier(IMistType type)
    {
        // A boxed union can expose the carrier name through ToString, including the erased refinement bases.
        var description = type is UnionType union
            ? "Union_" + string.Join("_", union.Constituents.Select(TypeClasses.Unaliased).Select(Argument).Order(StringComparer.Ordinal))
            : Describe(type);
        return Claim("", description);
    }

    public CsNamed Claim(string scope, string description, HashSet<string>? members = null)
    {
        var readable = description.Replace("<", "_Of_", StringComparison.Ordinal).Replace(",", "_And_", StringComparison.Ordinal).Replace(">", "", StringComparison.Ordinal);
        var stem = new string(readable.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray());
        var name = stem;
        for(var attempt = 0; Encoding.UTF8.GetByteCount(name) > Limit || members?.Contains(name) == true || !taken.Add(PathOf(scope, name)); attempt++)
        {
            var identity = Encoding.UTF8.GetBytes($"{description}#{attempt}");
            var suffix = "_" + System.Convert.ToHexString(SHA256.HashData(identity), 0, 8);
            var prefix = stem[..Math.Min(stem.Length, Limit - suffix.Length)];
            while(Encoding.UTF8.GetByteCount(prefix) + suffix.Length > Limit)
            {
                prefix = prefix[..^1];
            }

            name = prefix + suffix;
        }

        return new CsNamed(scope, name);
    }

    private static string PathOf(string scope, string name)
    {
        return scope.Length == 0 ? name : scope + "." + name;
    }

    internal static string Describe(IMistType type)
    {
        return Spell(type, false);
    }

    private static string Argument(IMistType type)
    {
        return Spell(type, true);
    }

    private static string Spell(IMistType type, bool qualified)
    {
        switch(type)
        {
            case ConstructedType closed:
                var owner = closed.Enclosing ?? closed.Definition.DeclaringType;
                var head = owner is null ? Spell(closed.Definition, qualified) : Spell(owner, qualified) + "__" + MistType.StripArity(closed.Definition.Name);
                var rank = closed.ClrNonVectorArrayRank is { } dimensions ? $"_Rank{dimensions}" : "";
                return head + rank + Arguments(closed.TypeArguments);
            case QualifiedType ownership:
                return ownership.Ownership + "_" + Argument(ownership.ReferentType);
            case UnionType union:
                return OptionalUnion.InnerType(union) is { } payload
                    ? "Optional_" + Argument(payload)
                    : "Union_" + string.Join("_Or_", union.Constituents.Select(Argument));
            case ITupleType tuple:
                return "Tuple" + Arguments(tuple.ElementTypes);
            case FunctionType function:
                var nominal = function.ClrDelegateType is { } target ? Argument(target) + "_" : "";
                return nominal + (function.IsPure ? "PureFunc" : "Func") + Arguments(function.ParameterTypes) + "_To_" + Argument(function.ReturnType);
            case LiftedType { Value: TypePackValue pack }:
                return "Pack" + Arguments(pack.Elements);
            case LiftedType literal:
                return Argument(literal.Type) + "_" + (literal.Value is char c ? $"U{(int)c:X4}" : literal.Name.Replace("-", "Minus", StringComparison.Ordinal));
            case RefinedType { IsAnonymous: true } refined:
                return Argument(refined.BaseType);
            case RefinementArgument refinement:
                return Argument(refinement.Refinement);
            case UnknownValueType runtime:
                return "Runtime_" + Argument(runtime.Domain);
            case UnknownType:
                return "Unknown";
            case DeclaredType declaration:
                var name = MistType.StripArity(declaration.Name);
                if(declaration.DeclaringType is { } outer)
                {
                    return Spell(outer, qualified) + "__" + name;
                }

                return qualified && declaration.NamespaceName is not ("Standard" or "System") ? PathOf(declaration.NamespaceName, name) : name;
            default:
                return type.Name;
        }
    }

    private static string Arguments(IReadOnlyList<IMistType> arguments)
    {
        return arguments.Count == 0 ? "" : "<" + string.Join(",", arguments.Select(Argument)) + ">";
    }
}