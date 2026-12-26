using System.Collections.Immutable;
using Mist.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged;

internal sealed record Representation(
    AnalyzedProgram Analysis,
    ImmutableDictionary<IMistType, CsType> Types,
    ImmutableDictionary<Method, CsSignature> Signatures)
{
    public static Representation Choose(AnalyzedProgram analysis)
    {
        var program = analysis.Program;
        var types = new Dictionary<IMistType, CsType>();
        CsType TypeOf(IMistType type)
        {
            if(types.TryGetValue(type, out var known))
            {
                return known;
            }

            var value = TypeClasses.Unaliased(type);
            var result = ReferenceEquals(value, type) ? ChooseType(value, TypeOf) : TypeOf(value);
            types.Add(type, result);
            return result;
        }

        foreach(var type in program.Types)
        {
            _ = TypeOf(type);
        }

        var methods = program.Declarations.SelectMany(type => type.Members.Select(member => member.Declaration)).Concat(program.Supplied);
        var signatures = methods.ToImmutableDictionary(method => method, method => new CsSignature(
            (CsNamed)TypeOf(method.DeclaringType!), method.Name, method is Constructor ? null : TypeOf(method.ReturnType),
            method.Modifiers.IsStatic, [.. method.ParametersList.Select(parameter => TypeOf(parameter.Type))]));
        return new Representation(analysis, types.ToImmutableDictionary(), signatures);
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

        if(type is ConcreteType { IsSupplied: false, TypeParametersList.Count: 0, DeclaringType: null } declared)
        {
            return new CsNamed(declared.NamespaceName, declared.Name);
        }

        throw new UnsupportedConstructException($"representation of {type.FullyQualifiedName}");
    }
}