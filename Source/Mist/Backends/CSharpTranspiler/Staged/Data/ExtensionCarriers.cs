using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed class ExtensionCarriers
{
    private readonly Dictionary<ExtensionBlock, ClassType> carriers = [];

    public ClassType Of(ExtensionBlock block)
    {
        if(carriers.TryGetValue(block, out var known))
        {
            return known;
        }

        var carrier = new ClassType(block.CarrierName, block.NamespaceName, null, null, null)
        {
            Assembly = block.Assembly ?? throw new UnsupportedConstructException("extension without a source assembly"),
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Internal, IsStatic = true },
        };
        carrier.TypeParametersList.AddRange(block.TypeParametersList);
        carrier.MethodsList.AddRange(block.MethodsList);
        carrier.PropertiesList.AddRange(block.PropertiesList);
        carriers.Add(block, carrier);
        return carrier;
    }

    public IMistType Close(ExtensionBlock block, TypeSubstitution closing)
    {
        var carrier = Of(block);
        if(block.TypeParametersList.Count == 0)
        {
            return carrier;
        }

        var arguments = block.TypeParametersList.Select(slot => closing.Apply(slot, interner: null)).ToArray();
        if(arguments.Any(argument => TypeParameterOccurrences.In(argument).Count > 0))
        {
            throw new UnsupportedConstructException("extension with an open receiver");
        }

        return new ConstructedType(carrier, arguments);
    }
}