using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Methods written a second time with each type parameter closed by <c>unknown</c>. A call through a view may pass a value of any
/// type, and the object behind the view closes the parameter with one: C# has no way to run the generic body on the pair, so a value
/// the closing does not hold goes to this copy, which reads both as <c>unknown</c>. A value it does hold still reaches the generic
/// body. The copy is a static member of the declaring type while the program is emitted, so every pass reads its body as it reads
/// one the program wrote. A body <see cref="UnknownBodyCloser"/> cannot close has no copy, and the value is cast as before.
/// </summary>
internal sealed class ViewedBodies : IDisposable
{
    [ThreadStatic]
    private static ViewedBodies? current;

    private readonly ViewedBodies? enclosing = current;
    private readonly IReadOnlyList<CompilationUnit> units;
    private readonly Dictionary<Method, Method?> copies = new(ReferenceEqualityComparer.Instance);

    private ViewedBodies(IReadOnlyList<CompilationUnit> units)
    {
        this.units = units;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        var entered = new ViewedBodies([.. SourceTypes.UnitsOf(model).Select(source => source.Unit)]);
        if(model.TypeInterner.ConstructedTypes.Any(UnknownViews.IsClosedWithUnknown))
        {
            entered.Discover([.. SourceBodies.Of(model).Where(root => !EmittedSources.IsStored(root.Owner)).Select(root => root.Root)], model.TypeInterner);
        }

        current = entered;
        return entered;
    }

    public static IDisposable Enter(IEnumerable<object> bodies, TypeInterner interner)
    {
        var entered = new ViewedBodies([]);
        entered.Discover(bodies, interner);
        current = entered;
        return entered;
    }

    public static Method? Of(Method method)
    {
        return CopyOf(method) is { } copy && AsyncPromotion.EmitsAsync(method) == AsyncPromotion.EmitsAsync(copy)
            && !UnionSpecialization.Specializes(method) ? copy : null;
    }

    public static Method? CopyOf(object member)
    {
        return member is Method method ? current?.copies.GetValueOrDefault(AsyncPromotion.Declaration(method)) : null;
    }

    public static bool Takes(Parameter parameter)
    {
        return parameter.Type is TypeParameter;
    }

    public static string? Unfit(Method method, IEnumerable<Parameter> erased)
    {
        var tested = erased.Where(Takes).ToList();
        if(tested.Count == 0 || Of(method) is not { } copy)
        {
            return null;
        }

        UnknownEntries.Used = true;
        var tests = tested.Select(parameter => $"{(HeldUnions.IsFilled(parameter.Type) ? $"{TypeNames.Of(HeldUnions.Runtime)}.Fits" : UnknownEntries.Fits)}<{TypeNameEmitter.Emit(parameter.Type)}>({IdentifierSpelling.Of(parameter.Name)})");
        var (holder, receiver) = copy.DeclaringBlock is { } block ? ($"{TypeNames.Of(block.NamespaceName, block.CarrierName)}.", IdentifierSpelling.Of(block.ReceiverParameterName))
            : ("", method.Modifiers.IsStatic ? null : "this");
        var arguments = method.ParametersList.Select(parameter => IdentifierSpelling.Of(parameter.Name)).Prepend(receiver).OfType<string>();
        var call = $"{holder}{IdentifierSpelling.Of(copy.Name)}({string.Join(", ", arguments)});";
        return $"if (!({string.Join(" && ", tests)})) {{ {(!AsyncPromotion.IsPromoted(method) && OptionalUnion.IsVoid(method.ReturnType) ? $"{call} return;" : $"return {call}")} }}";
    }

    public void Dispose()
    {
        foreach(var unit in units)
        {
            _ = unit.Extensions.RemoveAll(block => block.MethodsList.Exists(copies.ContainsValue));
        }

        foreach(var copy in copies.Values.OfType<Method>().Where(copy => copy.DeclaringBlock is null))
        {
            _ = copy.DeclaringType!.MethodsList.Remove(copy);
        }

        current = enclosing;
    }

    private void Discover(IEnumerable<object> bodies, TypeInterner interner)
    {
        var pending = new Queue<object>(bodies);
        while(pending.TryDequeue(out var body))
        {
            foreach(var call in BodyWalker.DescendantsAndSelf(body).OfType<InvocationExpression>())
            {
                if(Viewed(call) is not { } method || copies.ContainsKey(method))
                {
                    continue;
                }

                var copy = UnknownBodyCloser.Close(method, IdentifierSpelling.Generated($"__{method.Name}_unknown", $"{copies.Count}"), interner);
                copies.Add(method, copy);
                if(copy is not null)
                {
                    Declare(method, copy);
                    pending.Enqueue(copy.Body!);
                }
            }
        }
    }

    private void Declare(Method method, Method copy)
    {
        if(copy.DeclaringBlock is not { } block)
        {
            copy.DeclaringType!.MethodsList.Add(copy);
            return;
        }

        block.MethodsList.Add(copy);
        units.FirstOrDefault(unit => unit.Extensions.Contains(method.DeclaringBlock!))?.Extensions.Add(block);
    }

    private static Method? Viewed(InvocationExpression call)
    {
        if(call is not { Method: { ProjectedBlock: null, DefaultDeclaration: null } called, DefaultClosing: null })
        {
            return null;
        }

        var method = AsyncPromotion.Declaration(called);

        var (written, receiver) = call.Receiver switch
        {
            MemberAccessExpression access => (access.TypeArguments, access.Receiver.Type),
            MethodReferenceExpression reference => (reference.TypeArguments, null),
            _ => ([], null),
        };
        var closing = called.ClosedBlock is { } block ? [.. block.TypeParametersList.Select(parameter => called.BlockClosing.Apply(parameter, interner: null)), .. written]
            : method.Modifiers.IsStatic || method.DeclaringBlock is not null ? written
            : receiver is not null && Ancestry.Unwrap(receiver) is ConstructedType view && method.DeclaringType is ClassType declaring
                && Ancestry.SubstitutionTo(view, declaring, interner: null) is { } reached
                ? [.. declaring.TypeParametersList.Select(parameter => reached.Apply(parameter, interner: null)), .. written] : [];
        return closing.Any(argument => argument is UnknownType) && method.ParametersList.Exists(Takes) ? method : null;
    }
}