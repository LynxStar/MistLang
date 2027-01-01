using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class ExtensionFragments
{
    public BindingFragments Binding { get; } = new();

    public ClassType Box { get; } = HandBuiltModel.Class("Box<>");

    public ClassType Crate { get; } = HandBuiltModel.Class("Crate<>");

    public IMistType Int => Binding.Built.Type("Int32");

    public IMistType Text => Binding.Built.Type("String");

    public ExtensionFragments()
    {
        Box.TypeParametersList.Add(new TypeParameter("T", 0, Box.Scope, Box));
        var item = new TypeParameter("T", 0, Crate.Scope, Crate);
        Crate.TypeParametersList.Add(item);
        Crate.BaseType = (MistType)Of(Box, item);
        Binding.Register(Box);
        Binding.Register(Crate);
    }

    public IMistType Of(ClassType definition, IMistType argument)
    {
        return Binding.Built.Interner.GetOrCreateConstructedType(definition, [argument]);
    }

    public ExtensionBlock Open(string parameter, ClassType definition, string label, TypeParameterConstraint? constraint = null)
    {
        var item = new TypeParameter(parameter, 0, new Scope(null), null);
        if(constraint is not null)
        {
            item.ConstraintsList.Add(constraint);
        }

        return Block("", Of(definition, item), label, item);
    }

    public ExtensionBlock Block(string namespaceName, IMistType receiver, string label, params TypeParameter[] parameters)
    {
        var block = DeclareBlock(Binding, namespaceName, receiver, label, parameters);
        block.PropertiesList.Add(new Property("Tag", Text, DeclarationFragments.Public) { DeclaringBlock = block });
        return block;
    }

    public static ExtensionBlock DeclareBlock(BindingFragments binding, string namespaceName, IMistType receiver, string label, params TypeParameter[] parameters)
    {
        return DeclareBlock(binding, namespaceName, receiver, label, declaration: null, parameters);
    }

    public static ExtensionBlock DeclareBlock(
        BindingFragments binding, string namespaceName, IMistType receiver, string label, ExtensionBlockDeclarationNode? declaration, params TypeParameter[] parameters)
    {
        var block = new ExtensionBlock("self", namespaceName, new Scope(null), declaration) { ResolvedReceiverType = receiver, CarrierName = label };
        block.TypeParametersList.AddRange(parameters);
        var registered = binding.Built.Model.GetOrAddNamespace(namespaceName).Extensions;
        if(!registered.TryGetValue(receiver, out var blocks))
        {
            blocks = [];
            registered.Add(receiver, blocks);
        }

        blocks.Add(block);
        return block;
    }

    public Method Method(ExtensionBlock block, string name, params IMistType[] parameters)
    {
        return DeclareMethod(block, name, Text, parameters.Select((type, i) => new Parameter($"p{i}", type)).ToArray());
    }

    public static Method DeclareMethod(ExtensionBlock block, string name, IMistType result, params Parameter[] parameters)
    {
        var method = new Method(name, result, [.. parameters], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclarationNode = new MethodDeclarationNode(),
        };
        block.MethodsList.Add(method);
        return method;
    }
}