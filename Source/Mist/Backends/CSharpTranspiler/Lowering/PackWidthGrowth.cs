using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class PackWidthGrowth
{
    private readonly SpecializationCycles<(TypeParameter Pack, string Shape), SpecializationUse> cycles = new();

    public SpecializationUse? Find(
        IHasTypeParameters declaration, IReadOnlyList<IMistType> arguments, Monomorph source, IReadOnlyList<int> widths)
    {
        var packIndex = 0;
        foreach(var (parameter, argument) in declaration.TypeParametersList.Zip(arguments))
        {
            if(!parameter.IsPack)
            {
                continue;
            }

            var targetWidth = widths[packIndex++];
            if(argument is not LiftedType { Value: TypePackValue pack })
            {
                continue;
            }

            foreach(var element in pack.Elements)
            {
                if(element is not SpreadType { Operand: TypeParameter operand } || !source.Binds(operand))
                {
                    continue;
                }

                var use = new SpecializationUse(declaration, arguments, parameter, argument);
                if(cycles.Add((operand, Shape(source.Widths)), (parameter, Shape(widths)),
                    targetWidth > source.Expansion(operand).Count, use) is { } growing)
                {
                    return growing;
                }
            }
        }

        return null;
    }

    public SpecializationUse? FindAnswering(Method slot, Method answer, IReadOnlyList<int> widths)
    {
        return Monomorph.PacksIn(slot.TypeParametersList).Zip(Monomorph.PacksIn(answer.TypeParametersList))
            .Select(packs => cycles.Add((packs.First, Shape(widths)), (packs.Second, Shape(widths)), strict: false,
                new SpecializationUse(answer, answer.TypeParametersList, packs.Second, packs.Second)))
            .FirstOrDefault(growing => growing is not null);
    }

    // Addition preserves the zero/nonzero shape, so a positive contribution on a cycle of shapes repeats.
    private static string Shape(IReadOnlyList<int> widths)
    {
        return new string([.. widths.Select(width => width == 0 ? '0' : '1')]);
    }
}