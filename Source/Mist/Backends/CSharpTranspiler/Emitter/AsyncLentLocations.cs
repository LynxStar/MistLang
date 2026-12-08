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
                    locations.RegisterCall(call.Method, call.Arguments);
                    break;
                case NewExpression creation:
                    locations.RegisterCall(creation.Constructor, creation.Arguments);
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

    private void RegisterCall(Method? target, IReadOnlyList<Expression> arguments)
    {
        if(AsyncBody(target) is not { } method)
        {
            return;
        }

        var parameters = method.ParametersList;
        for(var i = 0; i < arguments.Count; i++)
        {
            var index = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(index < parameters.Count && LendingConvention.ByLocation(parameters[index]) && Lender(arguments[i]) is { Parameter: null } local)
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

    public static void EmitArgument(Expression argument, Method method, Parameter parameter, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var asynchronous = AsyncBody(method)!;
        string reason;
        if(Lender(argument) is { } local && LocalNames.HasCell(local))
        {
            if(target is null || BodyEmitter.SameLocationType(local.Type, target))
            {
                writer.Append(LocalNames.Identifier(local));
                return;
            }

            reason = "the lender and parameter require different storage types";
        }
        else
        {
            reason = MissingCellReason(argument);
        }

        var slot = method.ParametersList.IndexOf(parameter);
        var declared = slot < 0 ? parameter : asynchronous.ParametersList[slot];
        // The declaration owns the stack-only refusal; a closed call signature alone cannot prove it was refused there.
        if(!LendingConvention.ByLocation(declared) || !RefusesCellType(declared))
        {
            Refuse(method, argument.Node, reason, diagnostics);
        }

        writer.Append("default!");
    }

    private static string MissingCellReason(Expression argument)
    {
        var reference = NamedLocal(argument);
        if(reference is { IsNarrowed: true })
        {
            return "the local reference is narrowed and cannot supply its original storage";
        }

        return reference?.Local switch
        {
            { Parameter: not null } => "the parameter is not an async borrowed parameter passed by location",
            { IsRef: true } => "the local is a lease or ref alias, not its own storage",
            { } local when LocalTiers.Current.IsLoan(local) => "the local is a lease or ref alias, not its own storage",
            { } local when RefStructs.Is(local.Type) => "the local's type is restricted to the stack",
            not null => "the local is introduced outside a standalone local declaration, for example by deconstruction or a pattern",
            _ => "the argument must name an owning local or an async borrowed parameter",
        };
    }

    private static LocalVariable? Lender(Expression argument)
    {
        return NamedLocal(argument) is { IsNarrowed: false } reference ? reference.Local : null;
    }

    private static LocalReferenceExpression? NamedLocal(Expression argument)
    {
        return argument switch
        {
            LocalReferenceExpression reference => reference,
            CloneExpression clone when CloneDemand.IsSkipped(clone) => NamedLocal(clone.Source),
            _ when BodyEmitter.SameValueConversion(argument) is { } inner => NamedLocal(inner),
            _ => null,
        };
    }

    public static void RefuseReceiver(Method method, DiagnosticBag diagnostics)
    {
        Refuse(method, method.DeclarationNode ?? method.Body!.Node, "its implicit struct receiver is passed by reference", diagnostics);
    }

    public static void CheckCellType(Method method, Parameter parameter, DiagnosticBag diagnostics)
    {
        if(RefusesCellType(parameter))
        {
            Refuse(method, parameter.DeclarationNode ?? method.DeclarationNode ?? method.Body!.Node, "the struct is restricted to the stack", diagnostics);
        }
    }

    private static bool RefusesCellType(Parameter parameter)
    {
        return RefStructs.Is(TypeNameEmitter.Closed(parameter.Type));
    }

    private static void Refuse(Method method, SyntaxNode at, string reason, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.AsyncLenderUnavailable, at, null, new NameValue(method.Name), new EnumValue(reason));
    }
}