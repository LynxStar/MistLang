using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal readonly record struct AsyncSlotValue(IMistType Type, Parameter? Parameter = null);

internal static class AsyncSlotParameters
{
    public static HashSet<Parameter> Of(Model model)
    {
        var parameters = new HashSet<Parameter>();
        var indirect = new HashSet<Parameter>();
        foreach(var source in SourceBodies.Of(model))
        {
            var nodes = BodyWalker.DescendantsAndSelf(source.Root).ToList();
            foreach(var node in nodes)
            {
                if(node is InvocationExpression { Method: { } callee } call)
                {
                    var method = AsyncPromotion.Declaration(callee);
                    if(method.Body is not null && !method.ParametersList.Any(parameter => parameter.IsFlattened))
                    {
                        var bindings = call.Arguments.Count == method.ParametersList.Count ? parameters : indirect;
                        bindings.UnionWith(method.ParametersList.Where(parameter => !parameter.Modifier.IsRef && AsyncSlotValues.Erased(parameter.Type)));
                    }
                }

                var otherCall = node switch
                {
                    FunctionReferenceExpression reference => reference.Method,
                    ObjectInitializerAssignment entry => entry.Add,
                    IndexExpression index => index.Slice?.Method,
                    _ => null,
                };
                if(otherCall is not null)
                {
                    indirect.UnionWith(AsyncPromotion.Declaration(otherCall).ParametersList);
                }
            }

            indirect.UnionWith(AsyncSlotValues.IndirectWrites(nodes).Select(local => local.Parameter).OfType<Parameter>());
        }

        if(parameters.Count > 0)
        {
            foreach(var type in SourceTypes.Of(model).OfType<ConcreteType>())
            {
                foreach(var answer in AsyncSlotContracts.Answers(type, model.TypeInterner))
                {
                    parameters.ExceptWith(answer.Member.ParametersList);
                }
            }
        }

        parameters.ExceptWith(indirect);
        return parameters;
    }

    public static AsyncSlotValue Target(object node, ValueTarget target, HashSet<Parameter> parameters)
    {
        if(target.Value is { } value && AsyncSlotValues.Erased(target.To) && node is InvocationExpression { Method: { } method } call)
        {
            var declared = AsyncPromotion.Declaration(method).ParametersList;
            for(var i = 0; i < call.Arguments.Count && i < declared.Count; i++)
            {
                if(ReferenceEquals(call.Arguments[i], value) && parameters.Contains(declared[i]))
                {
                    return new AsyncSlotValue(target.To, declared[i]);
                }
            }
        }

        return new AsyncSlotValue(target.To);
    }
}