using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class SpecializationGrowth(ProgramModelClass model, DiagnosticBag diagnostics)
{
    private readonly SpecializationCycles<TypeParameter, SpecializationUse> cycles = new();

    public bool Unbounded { get; private set; }

    public bool Reaches(IHasTypeParameters declaration, IReadOnlyList<IMistType> arguments, IReadOnlyList<TypeParameter> own)
    {
        foreach(var (parameter, argument) in declaration.TypeParametersList.Zip(arguments))
        {
            foreach(var (target, part) in Positions(parameter, argument))
            {
                foreach(var (source, strict) in Occurrences(part, strict: false))
                {
                    var declared = source is PackElementType element ? element.Pack : source;
                    if(source.IsPack || source.IsDependent || !own.Contains(declared)
                        || source is PackElementType { Pack.PackLength: null })
                    {
                        continue;
                    }

                    var use = new SpecializationUse(declaration, arguments, parameter, argument);
                    if(cycles.Add(source, target, strict, use) is { } cycle)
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

    private static IEnumerable<(TypeParameter Target, IMistType Part)> Positions(TypeParameter parameter, IMistType argument)
    {
        if(!parameter.IsPack)
        {
            if(!parameter.IsDependent)
            {
                yield return (parameter, argument);
            }

            yield break;
        }

        if(parameter.PackLength is null || argument is not LiftedType { Value: TypePackValue pack })
        {
            yield break;
        }

        var index = 0;
        foreach(var part in pack.Elements)
        {
            if(part is SpreadType spread)
            {
                if(spread.Operand is not TypeParameter { PackLength: { } length } source)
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
    private static IEnumerable<(TypeParameter Parameter, bool Strict)> Occurrences(IMistType argument, bool strict)
    {
        if(argument is SpreadType { Operand: TypeParameter { PackLength: { } length } pack })
        {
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
            _ => [],
        };

        var nested = strict || argument is ConstructedType or TupleType or NamedTupleType or FunctionType;

        foreach(var child in children)
        {
            foreach(var occurrence in Occurrences(child, nested))
            {
                yield return occurrence;
            }
        }
    }
}