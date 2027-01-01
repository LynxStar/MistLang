using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal sealed class ExtensionCarriers
{
    private readonly Dictionary<ExtensionBlock, ClassType> carriers = [];
    private readonly Dictionary<(Method, bool), Method> projected = [];

    public MethodKey Supplied(Method method, ExtensionBlock block, TypeSubstitution closing, bool query = false)
    {
        if(!projected.TryGetValue((method, query), out var target))
        {
            var carrier = new ClassType(query ? "Queryable" : block.CarrierName, block.NamespaceName, null, null, null) { Assembly = MistAssembly.Ambient };
            var receiver = new Parameter(block.ReceiverParameterName, block.ResolvedReceiverType!, method.ClrReceiver!.Value);
            target = new Method(method.Name, method.ReturnType, [receiver, .. method.ParametersList], method.Modifiers with { IsStatic = true })
            {
                DeclaringType = carrier,
            };
            target.TypeParametersList.AddRange(block.TypeParametersList.Concat(method.TypeParametersList).OrderBy(parameter => parameter.Ordinal));
            projected.Add((method, query), target);
        }

        var arguments = target.TypeParametersList.Select(parameter => closing.Apply(parameter, null)).ToArray();
        if(arguments.Any(argument => TypeParameterOccurrences.In(argument).Count > 0 || TypeParameterOccurrences.BearsUnknown(argument)))
        {
            throw new UnsupportedConstructException("call: supplied extension with an open or unknown type argument");
        }

        return new MethodKey(target, target.DeclaringType!, [.. arguments]);
    }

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