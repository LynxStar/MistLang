using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ILocalFunctionList
{
    ILocalSignature Begin(LocalFunctionDeclarationNode node);
}

internal interface ILocalSignature
{
    MemberModifiers Modifiers();
    void RefuseModifier(string spelling);
    void RefuseGeneric(string name);
    void RecoveryScope(TypeParameterListNode parameters);
    void MemberScope();
    void ResolveParameters();
    TypeResolution ResolveReturn();
    IMistType WrapTask(IMistType result);
    void Create(string name, MemberModifiers modifiers, IMistType returned, bool failed);
    void ResolveConstraints();
    void BindPredicates();
    void Register();
}

internal interface ILocalBody
{
    void AddParameter(IParameter parameter);
    void DeclareParameter(int index);
    IMistType? TaskArgument(IMistType returned);
    void Bind(IMethod enclosing, IMistType result, bool isAsync, bool failed, IMistType? exitCode);
}

internal static class LocalFunctionBinding
{
    public static void Declare(IReadOnlyList<StatementNode> nodes, ILocalFunctionList list)
    {
        for(var i = 0; i < nodes.Count; i++)
        {
            var statement = nodes[i];
            if(DeclarationBinding.TailForm(statement) != WithTailForm.None)
            {
                return;
            }

            if(statement is LocalFunctionDeclarationStatementStatementNode declaration)
            {
                Signature(declaration.LocalFunction, list.Begin(declaration.LocalFunction));
            }
        }
    }

    public static void Signature(LocalFunctionDeclarationNode node, ILocalSignature site)
    {
        var name = node.Name.Lexeme;
        var modifiers = site.Modifiers();
        var refused = Refused(modifiers);
        for(var i = 0; i < refused.Count; i++)
        {
            site.RefuseModifier(refused[i]);
        }

        if(node.TypeParams is TypeParameterListNode parameters)
        {
            site.RefuseGeneric(name);
            site.RecoveryScope(parameters);
        }
        else
        {
            site.MemberScope();
        }

        site.ResolveParameters();
        var declared = site.ResolveReturn();
        var returned = declared.Type;
        if(modifiers.IsAsync)
        {
            returned = site.WrapTask(returned);
        }

        site.Create(name, modifiers, returned, declared.IsFailed);
        if(node.TypeParams is null)
        {
            site.ResolveConstraints();
            site.BindPredicates();
        }

        site.Register();
    }

    public static List<string> Refused(MemberModifiers modifiers)
    {
        var refused = new List<string>();
        if(modifiers.IsSealed)
        {
            refused.Add("sealed");
        }

        if(modifiers.IsIntrinsic)
        {
            refused.Add("intrinsic");
        }

        if(modifiers.IsReadonly && !modifiers.IsPure && !modifiers.IsLocal)
        {
            refused.Add("readonly");
        }

        if(modifiers.IsOwned)
        {
            refused.Add("owned");
        }

        if(modifiers.IsRef)
        {
            refused.Add("ref");
        }

        if(modifiers.Discipline == SubstructuralDiscipline.Affine)
        {
            refused.Add("affine");
        }
        else if(modifiers.Discipline == SubstructuralDiscipline.Linear)
        {
            refused.Add("linear");
        }
        else if(modifiers.Discipline == SubstructuralDiscipline.Relevant)
        {
            refused.Add("relevant");
        }

        return refused;
    }

    public static void BindBody(IMethod function, bool failed, ILocalBody site)
    {
        var parameters = function.Parameters;
        for(var i = 0; i < parameters.Count; i++)
        {
            site.AddParameter(parameters[i]);
        }

        for(var i = 0; i < parameters.Count; i++)
        {
            site.DeclareParameter(i);
        }

        var isAsync = function.Modifiers.IsAsync;
        var result = function.ReturnType;
        if(isAsync && site.TaskArgument(result) is IMistType argument)
        {
            result = argument;
        }

        site.Bind(function, result, isAsync, failed, null);
    }
}