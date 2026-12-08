using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class AsyncLentLocations
{
    private readonly HashSet<LocalVariable> lenders = [];
    private readonly HashSet<Parameter> borrowed = [];

    public static Method? AsyncBody(Method? method)
    {
        var declaration = method?.SourceDeclaration ?? method;
        return declaration?.Body is not null && AsyncPromotion.EmitsAsync(declaration) ? declaration : null;
    }

    public static bool TakesCell(Method? method, Parameter parameter)
    {
        return LendingConvention.ByLocation(parameter) && AsyncBody(method) is not null;
    }

    public static bool RefusesSlot(Method slot, Method answer, DiagnosticBag diagnostics)
    {
        var contract = AsyncBody(slot);
        var implementation = AsyncBody(answer);
        if((contract is null && implementation is null) || CellPositions(contract).SequenceEqual(CellPositions(implementation)))
        {
            return false;
        }

        var member = implementation ?? contract!;
        Refuse(member, member.DeclarationNode ?? member.Body!.Node,
            $"abstract member '{slot.Name}' and its implementation pass the borrowed parameter differently", diagnostics);
        return true;
    }

    private static IEnumerable<int> CellPositions(Method? asynchronous)
    {
        for(var i = 0; asynchronous is not null && i < asynchronous.ParametersList.Count; i++)
        {
            if(LendingConvention.ByLocation(asynchronous.ParametersList[i]))
            {
                yield return i;
            }
        }
    }

    public static string CellType(string type)
    {
        return $"global::System.Runtime.CompilerServices.StrongBox<{type}>";
    }

    public static AsyncLentLocations In(Block body, Method? method)
    {
        var locations = new AsyncLentLocations();
        locations.RegisterParameters(method);
        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            switch(node)
            {
                case InvocationExpression call:
                    locations.RegisterCall(call);
                    break;
                case LocalFunctionStatement function:
                    locations.RegisterParameters(function.Function);
                    break;
            }
        }

        locations.KeepOwners(body);
        return locations;
    }

    private void RegisterParameters(Method? method)
    {
        if(AsyncBody(method) is { } declaration)
        {
            borrowed.UnionWith(declaration.ParametersList.Where(LendingConvention.ByLocation));
        }
    }

    private void RegisterCall(InvocationExpression call)
    {
        if(AsyncBody(call.Method) is not { } method)
        {
            return;
        }

        var parameters = method.ParametersList;
        for(var i = 0; i < call.Arguments.Count; i++)
        {
            var index = ValuePack.SlotOf(parameters, call.Arguments.Count, i);
            if(index < parameters.Count && LendingConvention.ByLocation(parameters[index]) && Lender(call.Arguments[i]) is { Parameter: null } local)
            {
                _ = lenders.Add(local);
            }
        }
    }

    private void KeepOwners(Block body)
    {
        if(lenders.Count > 0)
        {
            // A cell must be the owner's original storage. Giving a lease local its own cell would duplicate the borrowed struct.
            lenders.IntersectWith(BodyWalker.DescendantsAndSelf(body).OfType<LocalDeclarationStatement>().Select(statement => statement.Local)
                .Where(local => lenders.Contains(local) && !local.IsRef && !LocalTiers.Current.IsLoan(local) && !RefStructs.Is(local.Type)));
        }
    }

    public bool Contains(LocalVariable local)
    {
        return local.Parameter is { } parameter ? borrowed.Contains(parameter) : lenders.Contains(local);
    }

    public static void EmitArgument(Expression argument, Method method, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(Lender(argument) is { } local && LocalNames.HasCell(local))
        {
            if(target is null || BodyEmitter.SameLocationType(local.Type, target))
            {
                writer.Append(LocalNames.Identifier(local));
                return;
            }

            Refuse(method, argument.Node, "the lender and parameter require different storage types", diagnostics);
        }
        else
        {
            Refuse(method, argument.Node, "the argument must name an owning local or an async borrowed parameter", diagnostics);
        }

        writer.Append("default!");
    }

    private static LocalVariable? Lender(Expression argument)
    {
        return argument switch
        {
            LocalReferenceExpression { IsNarrowed: false } local => local.Local,
            CloneExpression clone when CloneDemand.IsSkipped(clone) => Lender(clone.Source),
            _ when BodyEmitter.SameValueConversion(argument) is { } inner => Lender(inner),
            _ => null,
        };
    }

    public static void RefuseReceiver(Method method, DiagnosticBag diagnostics)
    {
        Refuse(method, method.DeclarationNode ?? method.Body!.Node, "its implicit struct receiver is passed by reference", diagnostics);
    }

    public static void CheckCellType(Method method, Parameter parameter, DiagnosticBag diagnostics)
    {
        if(RefStructs.Is(TypeNameEmitter.Closed(parameter.Type)))
        {
            Refuse(method, parameter.DeclarationNode ?? method.DeclarationNode ?? method.Body!.Node, "the struct is restricted to the stack", diagnostics);
        }
    }

    private static void Refuse(Method method, SyntaxNode at, string reason, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.AsyncLenderUnavailable, at, null, new NameValue(method.Name), new EnumValue(reason));
    }
}