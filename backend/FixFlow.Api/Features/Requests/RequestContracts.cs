using FixFlow.Api.Features.Users;

namespace FixFlow.Api.Features.Requests;

/// <summary>Who is asking: from the token only, built by the controller.</summary>
public record RequestActor(Guid UserId, UserRole Role);

/// <summary>
/// Status may repeat (?status=Submitted&amp;status=Assigned). Search matches the number or the text. TechnicianId keeps
/// requests that technician holds now (a technician's own queue, or a Supervisor looking at one person's work).
/// </summary>
public record RequestQuery(RequestStatus[]? Status, string? Search, Guid? TechnicianId, int Page = 1, int PageSize = 20);

/// <summary>DisplayName is null for an erased user; Removed marks a soft-deleted or erased one (CLAUDE.md §7.4).</summary>
public record RequestPerson(Guid Id, string? DisplayName, bool Removed);

/// <summary>LocationPath runs from the building down, e.g. ["Main building", "Floor 1", "Room 101"]; empty when none.</summary>
public record RequestListItem(
    Guid Id, int Number, string Title, RequestStatus Status, RequestPriority SuggestedPriority, RequestPriority? Priority,
    string CategoryName, string[] LocationPath, RequestPerson Requester, RequestPerson? Technician,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>One period of a technician holding the request; EndedAt null = now.</summary>
public record AssignmentItem(RequestPerson Technician, RequestPerson AssignedBy, DateTimeOffset AssignedAt, DateTimeOffset? EndedAt);

/// <summary>One status move; Note is the reason or resolution note when the move needs one.</summary>
public record StatusChangeItem(
    RequestStatus FromStatus, RequestStatus ToStatus, RequestPerson ChangedBy, DateTimeOffset ChangedAt, string? Note);

/// <summary>D11: the requester's rating of a closed request.</summary>
public record RatingItem(int Stars, string? Comment, DateTimeOffset RatedAt);

/// <summary>
/// Actions lists what this caller may do now (see <see cref="RequestActions"/>), so the UI never guesses the rules.
/// Assignments and History are newest first.
/// </summary>
public record RequestDetails(
    Guid Id, int Number, string Title, string Description, RequestStatus Status,
    RequestPriority SuggestedPriority, RequestPriority? Priority,
    Guid CategoryId, string CategoryName, Guid? LocationId, string[] LocationPath,
    RequestPerson Requester, RequestPerson? Technician, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? ResolvedAt, DateTimeOffset? ClosedAt, RatingItem? Rating,
    string RowVersion, string[] Actions, IReadOnlyList<AssignmentItem> Assignments, IReadOnlyList<StatusChangeItem> History);

/// <summary>
/// A status move (Phase 9). Action is one of the move names in <see cref="RequestActions"/>, as listed in the request's
/// Actions; Note is required for reject, resolve and notFixed.
/// </summary>
public record TransitionRequest(string? Action, string? Note);

/// <summary>D11: 1–5 stars and an optional comment.</summary>
public record RateRequest(int? Stars, string? Comment);

/// <summary>Assign or reassign (Supervisor). RowVersion is the version the Supervisor was looking at.</summary>
public record AssignRequest(Guid? TechnicianId, string? RowVersion);

/// <summary>An eligible technician and how many open requests (Assigned or In progress) they hold now.</summary>
public record TechnicianItem(Guid Id, string DisplayName, int OpenCount);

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
    /// <summary>A Supervisor, while Submitted, Assigned or In progress (requirements §3: Assign and Reassign).</summary>
    public const string Assign = "assign";

    // Status moves (requirements §3); RequestService.Moves says from where, to where, and who.
    public const string Reject = "reject";
    public const string Start = "start";
    public const string Resolve = "resolve";
    public const string Confirm = "confirm";
    public const string Close = "close";
    public const string NotFixed = "notFixed";

    /// <summary>The owner, once, after Closed (D11).</summary>
    public const string Rate = "rate";

    /// <summary>Write in the conversation: the owner, a Supervisor, or the current technician, while the request is open.</summary>
    public const string Comment = "comment";
}
