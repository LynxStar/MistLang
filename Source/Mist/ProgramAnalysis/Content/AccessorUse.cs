using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Content;

internal sealed record AccessorUse(MemberRun? Get, MemberRun? Set, Property? Count, Expression? FromEnd);