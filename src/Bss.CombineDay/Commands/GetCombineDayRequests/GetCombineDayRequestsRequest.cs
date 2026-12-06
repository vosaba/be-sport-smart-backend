using Bss.CombineDay.Dto;

namespace Bss.CombineDay.Commands.GetCombineDayRequests;

public class GetCombineDayRequestsRequest;

public sealed record GetCombineDayRequestsResponse
{
    /// <summary>Newest first: the last 12 months, and any older request that still has an open ticket.</summary>
    public required CombineDayRequestDto[] Requests { get; init; }
}
