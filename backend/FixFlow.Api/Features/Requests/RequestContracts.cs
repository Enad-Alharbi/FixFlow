using FixFlow.Api.Features.Users;

namespace FixFlow.Api.Features.Requests;

/// <summary>Who is asking: from the token only, built by the controller.</summary>
public record RequestActor(Guid UserId, UserRole Role);

/// <summary>Status may repeat (?status=Submitted&amp;status=Assigned). Search matches the number or the text.</summary>
public record RequestQuery(RequestStatus[]? Status, string? Search, int Page = 1, int PageSize = 20);

/// <summary>DisplayName is null for an erased user; Removed marks a soft-deleted or erased one (CLAUDE.md §7.4).</summary>
public record RequestPerson(Guid Id, string? DisplayName, bool Removed);

/// <summary>LocationPath runs from the building down, e.g. ["Main building", "Floor 1", "Room 101"]; empty when none.</summary>
public record RequestListItem(
    Guid Id, int Number, string Title, RequestStatus Status, RequestPriority SuggestedPriority, RequestPriority? Priority,
    string CategoryName, string[] LocationPath, RequestPerson Requester, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>Actions lists what this caller may do now ("edit", "triage", "cancel"), so the UI never guesses the rules.</summary>
public record RequestDetails(
    Guid Id, int Number, string Title, string Description, RequestStatus Status,
    RequestPriority SuggestedPriority, RequestPriority? Priority,
    Guid CategoryId, string CategoryName, Guid? LocationId, string[] LocationPath,
    RequestPerson Requester, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string RowVersion, string[] Actions);

public record CreateRequestRequest(
    string? Title, string? Description, Guid? CategoryId, Guid? LocationId, RequestPriority? SuggestedPriority);

/// <summary>
/// The whole editable state. Which fields the caller may change depends on role and status (requirements §4); sending
/// an unchanged value for a field you can't edit is fine, changing it is 403 request.field_not_editable.
/// </summary>
public record UpdateRequestRequest(
    string? Title, string? Description, Guid? CategoryId, Guid? LocationId,
    RequestPriority? SuggestedPriority, RequestPriority? Priority, string? RowVersion);

public static class RequestActions
{
    /// <summary>Title, description, suggested priority, category, location: the owner, while Submitted.</summary>
    public const string Edit = "edit";
    /// <summary>Final priority, category, location: a Supervisor, while the request is open.</summary>
    public const string Triage = "triage";
    /// <summary>The owner, while Submitted (D4).</summary>
    public const string Cancel = "cancel";
}
