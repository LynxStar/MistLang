using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Construction;

internal sealed class RecordedArguments : ITypeArgumentEntities
{
    private readonly Dictionary<string, IMistType> named = new(StringComparer.Ordinal);

    public RecordedArguments()
    {
        named["Owner"] = HandBuiltModel.OwnedClass("Owner");
        named["Open"] = new TypeParameter("Open", 0, new Scope(null), null);
        named["Shared"] = new TypeParameter("Shared", 0, new Scope(null), null);
        named["View"] = new QualifiedType(HandBuiltModel.OwnedClass("Seen"), OwnershipKind.Borrowed);
        named["MaybeView"] = HandBuiltModel.Class("MaybeView");
        named["Maybe"] = HandBuiltModel.Class("Maybe");
        named["Ts"] = new SpreadType(HandBuiltModel.Class("Ts"));
    }

    public List<string> Log { get; } = [];

    public List<SyntaxNode> Refused { get; } = [];

    public Dictionary<string, string> SlotValues { get; } = new(StringComparer.Ordinal);

    public IMistType? LiftedTrue { get; set; }

    public bool CompletesStorage { get; init; } = true;

    public IMistType Failure => ErrorType.Instance;

    public IMistType Named(string name)
    {
        if(!named.TryGetValue(name, out var type))
        {
            type = HandBuiltModel.Class(name);
            named.Add(name, type);
        }

        return type;
    }

    public static TypeArgumentListNode Written(string arguments)
    {
        return ParsedSyntax.Parse(arguments, MistParser.WithPositions.ParseTypeArgumentList);
    }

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
        Log.Add($"value:{slot.Name}");
        return SlotValues.TryGetValue(slot.Name, out var value) ? Named(value) : null;
    }

    public IMistType? Refinement(IMistType argument, ITypeParameter slot)
    {
        Log.Add($"refinement:{argument.Name}:{slot.Name}");
        return argument.Name == "Bounded" ? Named("Refinement") : null;
    }

    public IMistType Resolve(TypeReferenceNode written)
    {
        return ResolveSingle(written.First);
    }

    public IMistType ResolveSingle(SingleTypeRefNode written)
    {
        var name = written is SpreadSingleTypeRefSingleTypeRefNode spread
            ? spread.Name.IDENTIFIER.Lexeme
            : Assert.IsType<NamedSingleTypeRefSingleTypeRefNode>(written).Name.IDENTIFIER.Lexeme;
        Log.Add(name);
        return Named(name);
    }

    public IMistType? SpreadOperand(IMistType argument)
    {
        return (argument as SpreadType)?.Operand;
    }

    public IMistType? OptionalInner(IMistType argument)
    {
        return argument.Name switch
        {
            "MaybeView" => Named("View"),
            "Maybe" => Named("Plain"),
            _ => null,
        };
    }

    public bool IsSharedRelevant(ITypeParameter parameter)
    {
        return parameter.Name == "Shared";
    }

    public bool IsOwned(IMistType referent)
    {
        Assert.False(referent is ITypeParameter or IQualifiedType);
        return referent.Name == "Owner";
    }

    public IMistType Qualify(IMistType referent, OwnershipKind mode)
    {
        return Named($"{mode}({referent.Name})");
    }

    public IMistType Unite(IReadOnlyList<IMistType> alternatives)
    {
        return Named(string.Join("|", alternatives.Select(type => type is ErrorType ? "error" : type.Name)));
    }

    public void CompleteStorage(IConcreteType declaration)
    {
        Log.Add($"complete:{declaration.Name}");
    }

    public IEnumerable<IMistType> StoredTypes(IConcreteType declaration)
    {
        return [];
    }

    public IMistType LiftSigned(long value)
    {
        return Lifted($"signed:{value}");
    }

    public IMistType LiftUnsigned(ulong value)
    {
        return Lifted($"unsigned:{value}");
    }

    public IMistType LiftBoolean(bool value)
    {
        return value && LiftedTrue is { } lifted ? lifted : Lifted($"boolean:{value}");
    }

    public IMistType LiftCharacter(string lexeme)
    {
        return Lifted($"character:{lexeme}");
    }

    public IMistType LiftPack(IReadOnlyList<IMistType> elements)
    {
        return Lifted($"pack:{string.Join(",", elements.Select(element => element.Name))}");
    }

    public void RefuseBorrowed(TypeArgumentNode written)
    {
        Refuse("borrowed", written);
    }

    public void RefuseOwned(QualifiedAlternativeNode written)
    {
        Refuse("owned", written);
    }

    public void RefuseRange(TypeArgumentNode written, string spelling, bool isSigned)
    {
        Refuse($"range:{spelling}:{(isSigned ? "signed" : "unsigned")}", written);
    }

    public void RefuseSpread(SyntaxNode written, IMistType operand)
    {
        Refuse($"spread:{operand.Name}", written);
    }

    public void RefuseForm(TypeArgumentNode written)
    {
        Refuse("form", written);
    }

    private IMistType Lifted(string value)
    {
        Log.Add(value);
        return Named(value);
    }

    private void Refuse(string reason, SyntaxNode written)
    {
        Log.Add($"refuse-{reason}");
        Refused.Add(written);
    }
}