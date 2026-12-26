using System.Collections.Immutable;
using Mist.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged;

internal sealed record Representation(
    AnalyzedProgram Analysis,
    ImmutableDictionary<IMistType, CsType> Types,
    ImmutableDictionary<IMistType, OptionalStorage> Optionals,
    ImmutableDictionary<MethodKey, CsSignature> Signatures,
    ImmutableDictionary<IMistType, TypeLayout> Layouts)
{
    public static Representation Choose(AnalyzedProgram analysis)
    {
        var program = analysis.Program;
        var types = new Dictionary<IMistType, CsType>(Defaultability.ClosingComparer);
        var optionals = new Dictionary<IMistType, OptionalStorage>(Defaultability.ClosingComparer);
        var reserved = program.Declarations.Select(item => item.Declaration.Name).ToHashSet(StringComparer.Ordinal);
        var serial = 0;
        string unique(string name)
        {
            var stem = name.Split('<')[0];
            string candidate;
            do
            {
                candidate = $"{stem}__{++serial}";
            }
            while(!reserved.Add(candidate));

            return candidate;
        }

        foreach(var item in program.Declarations)
        {
            var declaration = item.Declaration;
            var name = item.Type is ConstructedType ? unique(declaration.Name) : declaration.Name;
            types.Add(item.Type, new CsNamed(declaration.NamespaceName, name));
            reserved.UnionWith(declaration.MethodsList.Select(method => method.Name));
            reserved.UnionWith(item.Table.Fields.Select(field => field.Declaration.Name));
            reserved.UnionWith(declaration.PropertiesList.Select(property => property.Name));
        }

        CsType typeOf(IMistType type)
        {
            if(types.TryGetValue(type, out var known))
            {
                return known;
            }

            var value = TypeClasses.Unaliased(type);
            if(TypeClasses.Payload(value) is { } payload)
            {
                if(!optionals.TryGetValue(value, out var storage))
                {
                    storage = OptionalStorage.Choose(payload, typeOf(payload));
                    optionals.Add(value, storage);
                }

                types.Add(type, storage.Type);
                return storage.Type;
            }

            var result = ReferenceEquals(value, type) ? ChooseType(value, typeOf) : typeOf(value);
            types.Add(type, result);
            return result;
        }

        foreach(var type in program.Types)
        {
            _ = typeOf(type);
        }

        var methods = program.Declarations.SelectMany(type => type.Members.Select(member => member.Signature)
            .Concat(type.Signatures.Select(item => item.Signature))).Concat(program.Supplied);
        var signatures = methods.ToImmutableDictionary(signature => signature.Key, signature =>
        {
            var key = signature.Key;
            var method = key.Declaration;
            var copy = method.DeclaringType != TypeClasses.Declaration(key.Owner);
            var name = copy || !key.Arguments.IsEmpty || method is Operator or MemberBody { Origin: Field or PropertyAccessor }
                ? unique(method.Name) : method.Name;
            return new CsSignature((CsNamed)typeOf(key.Owner), name, method is Constructor ? null : typeOf(signature.Result),
                method.Modifiers.IsStatic, [.. signature.Parameters.Select(typeOf)]);
        });
        var layouts = program.Declarations.ToImmutableDictionary(type => type.Type,
            type => TypeLayout.Choose(type, typeOf, signatures), Defaultability.ClosingComparer);
        return new Representation(analysis, types.ToImmutableDictionary(types.Comparer), optionals.ToImmutableDictionary(optionals.Comparer), signatures, layouts);
    }

    private static CsType ChooseType(IMistType type, Func<IMistType, CsType> represent)
    {
        if(OptionalUnion.IsVoid(type))
        {
            return new CsVoid();
        }

        if(TypeClasses.ArrayElement(type) is { } element)
        {
            return new CsArray(represent(element));
        }

        if(ClrSpelling.MetadataName(type) is { } metadata && !metadata.Contains('`'))
        {
            var separator = metadata.LastIndexOf('.');
            return new CsNamed(metadata[..separator], metadata[(separator + 1)..]);
        }

        throw new UnsupportedConstructException($"representation of {type.FullyQualifiedName}");
    }
}