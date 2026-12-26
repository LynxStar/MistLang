using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ClosedDeclarations;
using Mist.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.LoweredBodies;

/// <summary>
/// The spike's switch (MIST-4560). With <c>MIST_SPIKE_LOWERED_BODIES=1</c> a member body that passes the eligibility
/// check is lowered and printed by <see cref="LoweredBodyPrinter"/>; every other body, and every body when the switch is
/// off, is emitted by the existing emitter exactly as before.
/// <list type="bullet">
/// <item><c>MIST_SPIKE_LOWERED_MILESTONE</c>: 1, 2 or 3, the last milestone to apply (default 3).</item>
/// <item><c>MIST_SPIKE_LOWERED_REPORT</c>: a file that gets one line per body with its outcome and reasons.</item>
/// <item><c>MIST_SPIKE_LOWERED_RANGE</c>: <c>from-to</c>, lowering only the eligible bodies numbered in that range, to
/// find the body behind a wrong output by halving.</item>
/// </list>
/// </summary>
internal static class LoweredBodyPath
{
    private static readonly string? Switch = Environment.GetEnvironmentVariable("MIST_SPIKE_LOWERED_BODIES");

    private static readonly string? Report = Environment.GetEnvironmentVariable("MIST_SPIKE_LOWERED_REPORT");

    private static readonly int Milestone = int.TryParse(Environment.GetEnvironmentVariable("MIST_SPIKE_LOWERED_MILESTONE"), out var last) ? last : 3;

    private static readonly (int From, int To) Range = ParseRange(Environment.GetEnvironmentVariable("MIST_SPIKE_LOWERED_RANGE"));

    private static readonly Lock Gate = new();

    private static int eligible;

    public static bool Enabled => Switch == "1";

    private static (int, int) ParseRange(string? text)
    {
        return text?.Split('-') is [var from, var to] && int.TryParse(from, out var low) && int.TryParse(to, out var high) ? (low, high) : (0, int.MaxValue);
    }

    /// <summary>
    /// Writes the body through the lowered path when it is eligible. False means nothing was written and the caller
    /// emits the body the existing way.
    /// </summary>
    public static bool TryEmit(Method method, Block body, CSharpWriter writer, MemberType? owner, bool plain)
    {
        var reasons = new List<string>();
        CheckBackend(method, owner, plain, reasons);
        var holder = owner is not ConcreteType concrete ? null
            : method is Constructor constructor && concrete.ConstructorsList.Contains(constructor) ? concrete
            : DropInsertion.StorageOwner(method, concrete);
        var lowered = BodyLowering.Lower(method, body, new LoweringFacts(
            FlowGraphs.Shared.Clones, () => LocalLifetimes.Plan(body, method, holder), FlowGraphs.Shared.WellKnown(WellKnownTypes.Boolean), Milestone));
        reasons.AddRange(lowered.Refusals);
        if(lowered is { Body: { } held, Plan: { } plan })
        {
            CheckReleases(method, body, held.Block, holder, plan, reasons);
        }

        string? text = null;
        if(reasons.Count == 0)
        {
            var scratch = writer.Fork();
            var printer = new LoweredBodyPrinter(scratch, method);
            printer.Print(lowered.Body!);
            reasons.AddRange(printer.Refusals.Distinct(StringComparer.Ordinal));
            text = scratch.ToString();
        }

        var taken = reasons.Count == 0;
        int number;
        lock(Gate)
        {
            number = taken ? eligible++ : -1;
        }

        if(taken && (number < Range.From || number >= Range.To))
        {
            taken = false;
            reasons.Add("spike: outside the requested range");
        }

        Record(method, body, taken, number, reasons, taken ? Releases(lowered.Body!.Block) : 0, lowered.Plan is not null);
        if(taken)
        {
            writer.Append(text!);
        }

        return taken;
    }

    /// <summary>
    /// The member-level machinery of the existing emitter that the lowered path does not reproduce. A member that
    /// involves any of it keeps its body on the existing path.
    /// </summary>
    private static void CheckBackend(Method method, MemberType? owner, bool plain, List<string> reasons)
    {
        if(!plain)
        {
            reasons.Add("backend: construction parameter, respelled parameters, captured context or constructor exit");
        }

        if(owner is not null && !ReferenceEquals(owner, method.DeclaringType))
        {
            reasons.Add("backend: body absorbed into another type");
        }

        if(AsyncPromotion.EmitsAsync(method))
        {
            reasons.Add("backend: member emitted async");
        }

        if(ConstructionLowering.TracksCall(method) || ConstructionLowering.ReceivesFromClr(method))
        {
            reasons.Add("backend: construction-tracking member");
        }

        if(Monomorph.InScope() is not null || UnionSpecialization.CopyOf(method) is not null)
        {
            reasons.Add("backend: per-width or per-closing copy");
        }

        if(ReceiverSpelling.Carries || ReceiverSpelling.This != "this")
        {
            reasons.Add("backend: carried or respelled receiver");
        }

        if(OwnedReceivers.Of(method) is not null)
        {
            reasons.Add("backend: owned receiver released by the member");
        }

        if(method.DeclaringType is StructType { BaseType: not null })
        {
            reasons.Add("backend: member of a derived struct");
        }
    }

    /// <summary>
    /// The existing emitter releases more than the plan's locals: a receiver, parameters and the storage a Drop ends,
    /// and it revises the plan's answer for some locals. A body where any of that applies stays on the existing path.
    /// </summary>
    private static void CheckReleases(Method method, Block body, LoweredBlock lowered, ConcreteType? holder, LifetimePlan plan, List<string> reasons)
    {
        if(DropInsertion.ReleasedParameters(method, body, plan).Count > 0)
        {
            reasons.Add("backend: parameter released by the member");
        }

        if(holder is not null && DropInsertion.ReleasedStorage(method, holder, plan).Count > 0)
        {
            reasons.Add("backend: storage released by the member");
        }

        if(Revised(lowered, plan))
        {
            reasons.Add("backend: release the backend decides differently from the plan");
        }
    }

    private static bool Revised(LoweredStatement statement, LifetimePlan plan)
    {
        return statement switch
        {
            Declare { Origin: LocalDeclarationStatement declaration } => DropInsertion.ReleaseOf(declaration, plan) != plan.ReleaseOf(declaration),
            LoweredBlock block => block.Statements.Exists(inner => Revised(inner, plan)),
            Branch branch => Revised(branch.Then, plan) || (branch.Otherwise is not null && Revised(branch.Otherwise, plan)),
            Loop loop => Revised(loop.Body, plan),
            _ => false,
        };
    }

    private static int Releases(LoweredStatement statement)
    {
        return statement switch
        {
            Release => 1,
            LoweredBlock block => block.Statements.Sum(Releases),
            Branch branch => Releases(branch.Then) + (branch.Otherwise is null ? 0 : Releases(branch.Otherwise)),
            Loop loop => Releases(loop.Body),
            _ => 0,
        };
    }

    private static void Record(Method method, Block body, bool taken, int number, List<string> reasons, int releases, bool planned)
    {
        if(Report is null)
        {
            return;
        }

        var statements = BodyWalker.DescendantsAndSelf(body).OfType<Statement>().Where(statement => statement is not Block)
            .Distinct(ReferenceEqualityComparer.Instance).Count();
        var kind = method switch
        {
            Constructor => "constructor",
            Operator => "operator",
            { DeclaringType: null } => "local function",
            { DeclaringBlock: not null } => "extension member",
            _ => "method",
        };
        var line = string.Join('\t',
            method.DeclaringType?.FullyQualifiedName ?? method.DeclaringBlock?.NamespaceName ?? "",
            method.Name,
            body.Node.Span.Start,
            kind,
            statements,
            taken ? "lowered" : "existing",
            number,
            string.Join(" | ", reasons.Distinct(StringComparer.Ordinal)),
            releases);
        if(Environment.GetEnvironmentVariable("MIST_SPIKE_CLOSED_REPORT") is not null)
        {
            var original = NodeCopies.Original(method);
            line += string.Join('\t', "", original.DeclaringType?.FullyQualifiedName ?? original.DeclaringBlock?.NamespaceName ?? "",
                original.Name, ReferenceEquals(body, NodeCopies.Original(body)) ? "shared" : "copied",
                planned, UnionSpecialization.Current() is not null, UnionSpecialization.CopyOf(method) is not null,
                Monomorph.InScope() is not null, ReceiverSpelling.Carries || ReceiverSpelling.This != "this");
        }

        lock(Gate)
        {
            File.AppendAllText(Report, line + Environment.NewLine);
        }
    }
}