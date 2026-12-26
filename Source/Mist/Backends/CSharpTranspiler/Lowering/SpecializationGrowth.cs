using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class SpecializationGrowth(ProgramModelClass model, DiagnosticBag diagnostics, MemberConditions conditions)
{
    // A spread can route the same element to different positions at different widths.
    private readonly SpecializationCycles<(TypeParameter Parameter, string State), SpecializationUse> cycles = new();

    public bool Unbounded { get; private set; }

    public bool Reaches(
        IHasTypeParameters declaration, IReadOnlyList<IMistType> arguments, TypeSubstitution closing,
        TypeSubstitution substitution, IReadOnlyDictionary<TypeParameter, string> sourceStates, IReadOnlyList<TypeParameter>? parameters = null)
    {
        parameters ??= declaration.TypeParametersList;
        var targetState = State(declaration, parameters, closing);

        foreach(var (parameter, argument) in parameters.Zip(arguments))
        {
            foreach(var (target, part) in Positions(parameter, argument, substitution))
            {
                foreach(var (source, strict) in Occurrences(part, substitution, strict: false))
                {
                    var origin = source.EnclosingParameter ?? source;
                    var declared = origin is PackElementType element ? element.Pack : origin;
                    if(source.IsPack || source.IsDependent || !sourceStates.TryGetValue(declared, out var state))
                    {
                        continue;
                    }

                    var use = new SpecializationUse(declaration, arguments, parameter, argument);
                    if(cycles.Add((origin, state), (target, targetState), strict, use) is { } cycle)
                    {
                        cycle.Report(model, diagnostics, BackendDiagnostics.UnboundedSpecialization);
                        Unbounded = true;
                        return true;
                    }
                }
            }
        }

        return Unbounded;
    }

    // The members of one extension block share its parameters, and a call of one is no step towards another.
    public string State(IHasTypeParameters declaration, IReadOnlyList<TypeParameter> parameters, TypeSubstitution substitution)
    {
        var widths = Widths(parameters, substitution);
        if(declaration is MemberType type)
        {
            return widths + conditions.State(type, substitution);
        }

        return declaration is Method { DeclaringBlock: { } block } member && !ReferenceEquals(parameters, declaration.TypeParametersList)
            ? $"{(member is ExtensionGetter ? member.Name : block.MethodsList.IndexOf(member))}:{widths}" : widths;
    }

    private static string Widths(IReadOnlyList<TypeParameter> parameters, TypeSubstitution substitution)
    {
        return string.Join(",", parameters.Where(parameter => parameter is { IsPack: true, PackLength: null })
            .Select(parameter => PackWidth(parameter, substitution)));
    }

    private static int? PackWidth(TypeParameter parameter, TypeSubstitution substitution)
    {
        return substitution.Bindings.GetValueOrDefault(parameter) is LiftedType { Value: TypePackValue pack }
            ? pack.Elements.Length : parameter.PackLength;
    }

    private static IEnumerable<(TypeParameter Target, IMistType Part)> Positions(
        TypeParameter parameter, IMistType argument, TypeSubstitution substitution)
    {
        if(!parameter.IsPack)
        {
            if(!parameter.IsDependent)
            {
                yield return (parameter, argument);
            }

            yield break;
        }

        if(argument is not LiftedType { Value: TypePackValue pack })
        {
            yield break;
        }

        var index = 0;
        foreach(var part in pack.Elements)
        {
            if(part is SpreadType spread)
            {
                if(spread.Operand is not TypeParameter { IsPack: true } source || PackWidth(source, substitution) is not { } length)
                {
                    yield break;
                }

                for(var element = 0; element < length; element++)
                {
                    yield return (parameter.ElementAt(index++), source.ElementAt(element));
                }
            }
            else
            {
                yield return (parameter.ElementAt(index++), part);
            }
        }
    }

    // Union normalization flattens and deduplicates, so only a constructor that survives normalization adds depth.
    private static IEnumerable<(TypeParameter Parameter, bool Strict)> Occurrences(
        IMistType argument, TypeSubstitution substitution, bool strict)
    {
        if(argument is SpreadType { Operand: TypeParameter { IsPack: true } pack })
        {
            var length = PackWidth(pack, substitution) ?? 0;
            for(var index = 0; index < length; index++)
            {
                yield return (pack.ElementAt(index), strict);
            }

            yield break;
        }

        if(argument is TypeParameter parameter)
        {
            yield return (parameter, strict);
            yield break;
        }

        var children = argument switch
        {
            UnionType union => union.Constituents,
            ConstructedType constructed => constructed.Enclosing is { } enclosing
                ? [.. constructed.TypeArguments, enclosing] : constructed.TypeArguments,
            TupleType tuple => tuple.ElementTypes,
            NamedTupleType tuple => tuple.ElementTypes,
            FunctionType function => [.. function.ParameterTypes, function.ReturnType],
            RefinedType refined => [refined.BaseType],
            LiftedType { Value: TypePackValue lifted } => lifted.Elements,
            SpreadType spread => [spread.Operand],
            MemberType or EnumType => TypeParameterReach.Around(((MistType)argument).DeclaringType),
            _ => [],
        };

        var nested = strict || argument is ConstructedType or TupleType or NamedTupleType or FunctionType or MemberType or EnumType;

        foreach(var child in children)
        {
            foreach(var occurrence in Occurrences(child, substitution, nested))
            {
                yield return occurrence;
            }
        }
    }
}