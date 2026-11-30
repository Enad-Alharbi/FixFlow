import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import type { Priority } from '../../shared/ui/priority/priority';
import type { RequestStatus } from '../../shared/ui/status-badge/status-badge';

/** The API's enum spellings (JsonStringEnumConverter). The UI primitives use camelCase keys: see statusKey/priorityKey. */
export type ApiRequestStatus =
  'Submitted' | 'Assigned' | 'InProgress' | 'Resolved' | 'Closed' | 'Rejected' | 'Cancelled';
export type ApiPriority = 'Low' | 'Medium' | 'High' | 'Critical';

export const API_STATUSES: ApiRequestStatus[] = [
  'Submitted',
  'Assigned',
  'InProgress',
  'Resolved',
  'Closed',
  'Rejected',
  'Cancelled',
];
export const API_PRIORITIES: ApiPriority[] = ['Low', 'Medium', 'High', 'Critical'];

/** displayName is null for an erased user; removed marks a soft-deleted or erased one. */
export interface RequestPerson {
  id: string;
  displayName: string | null;
  removed: boolean;
}

/** Mirrors RequestListItem (Features/Requests). locationPath runs from the building down. */
export interface RequestListItem {
  id: string;
  number: number;
  title: string;
  status: ApiRequestStatus;
  suggestedPriority: ApiPriority;
  /** null until a Supervisor sets it (D8); the suggestion stands in. */
  priority: ApiPriority | null;
  categoryName: string;
  locationPath: string[];
  requester: RequestPerson;
  /** Who holds it now (Phase 8); null until a Supervisor assigns it. */
  technician: RequestPerson | null;
  createdAt: string;
  updatedAt: string;
}

/** Status moves (D29): POST /transitions with one of these. */
export type RequestMove =
  'start' | 'resolve' | 'confirm' | 'notFixed' | 'close' | 'reject' | 'cancel';

/** What the caller may do now, decided by the server (D26, D29). */
export type RequestAction = 'edit' | 'triage' | 'assign' | 'rate' | 'comment' | RequestMove;

/** The moves that need a reason or resolution note (D29). */
export const NOTE_MOVES: RequestMove[] = ['resolve', 'notFixed', 'reject'];

/** One status change; note is the reason or resolution note. */
export interface StatusChangeItem {
  fromStatus: ApiRequestStatus;
  toStatus: ApiRequestStatus;
  changedBy: RequestPerson;
  changedAt: string;
  note: string | null;
}

/** One message in the conversation (D30); body is null once deleted. */
export interface CommentItem {
  id: string;
  author: RequestPerson;
  body: string | null;
  isInternal: boolean;
  createdAt: string;
  deleted: boolean;
  canDelete: boolean;
}

/** A file on the request (D31); contentType is what the API detected from the bytes. */
export interface AttachmentItem {
  id: string;
  fileName: string;
  contentType: string;
  size: number;
  uploadedBy: RequestPerson;
  createdAt: string;
  canDelete: boolean;
}

export interface RatingItem {
  stars: number;
  comment: string | null;
  ratedAt: string;
}

/** One period of a technician holding the request; endedAt null = now. */
export interface AssignmentItem {
  technician: RequestPerson;
  assignedBy: RequestPerson;
  assignedAt: string;
  endedAt: string | null;
}

/** An eligible technician (active, Technician role, this tenant) and their open work (Assigned + In progress). */
export interface TechnicianItem {
  id: string;
  displayName: string;
  openCount: number;
}

export interface RequestDetails extends RequestListItem {
  description: string;
  categoryId: string;
  locationId: string | null;
  rowVersion: string;
  actions: RequestAction[];
  /** Newest first. */
  assignments: AssignmentItem[];
  /** Newest first; requests from before Phase 9 have none. */
  history: StatusChangeItem[];
  resolvedAt: string | null;
  closedAt: string | null;
  rating: RatingItem | null;
}

export interface CreateRequestBody {
  title: string;
  description: string;
  categoryId: string;
  locationId: string | null;
  suggestedPriority: ApiPriority;
}

export interface UpdateRequestBody extends CreateRequestBody {
  priority: ApiPriority | null;
  rowVersion: string;
}

export const REQUESTS_URL = `${environment.apiUrl}/api/requests`;
export const TECHNICIANS_URL = `${environment.apiUrl}/api/technicians`;

/** "REQ-000123": the per-tenant number as people say it. */
export const requestNumber = (n: number) => `REQ-${String(n).padStart(6, '0')}`;
export const statusKey = (s: ApiRequestStatus) =>
  (s.charAt(0).toLowerCase() + s.slice(1)) as RequestStatus;
export const priorityKey = (p: ApiPriority) => p.toLowerCase() as Priority;

@Injectable({ providedIn: 'root' })
export class RequestsApi {
  private readonly http = inject(HttpClient);

  create(body: CreateRequestBody): Promise<RequestDetails> {
    return firstValueFrom(this.http.post<RequestDetails>(REQUESTS_URL, body));
  }

  /** The whole editable state plus the version it was read at (409 concurrency.conflict if it changed since). */
  update(id: string, body: UpdateRequestBody): Promise<RequestDetails> {
    return firstValueFrom(this.http.put<RequestDetails>(`${REQUESTS_URL}/${id}`, body));
  }

  /** Assign or reassign (Supervisor), with the version the Supervisor was looking at. */
  assign(id: string, technicianId: string, rowVersion: string): Promise<RequestDetails> {
    return firstValueFrom(
      this.http.post<RequestDetails>(`${REQUESTS_URL}/${id}/assign`, { technicianId, rowVersion }),
    );
  }

  /** A status move; the server checks who and when (409 request.invalid_transition). */
  transition(id: string, action: RequestMove, note: string | null): Promise<RequestDetails> {
    return firstValueFrom(
      this.http.post<RequestDetails>(`${REQUESTS_URL}/${id}/transitions`, { action, note }),
    );
  }

  /** D11: the owner, once, after Closed. */
  rate(id: string, stars: number, comment: string | null): Promise<RequestDetails> {
    return firstValueFrom(
      this.http.post<RequestDetails>(`${REQUESTS_URL}/${id}/rating`, { stars, comment }),
    );
  }

  /** internal: Technicians and Supervisors only (D12). */
  comment(id: string, body: string, internal: boolean): Promise<CommentItem> {
    return firstValueFrom(
      this.http.post<CommentItem>(`${REQUESTS_URL}/${id}/comments`, { body, internal }),
    );
  }

  deleteComment(id: string, commentId: string): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${REQUESTS_URL}/${id}/comments/${commentId}`));
  }

  uploadAttachment(id: string, file: File): Promise<AttachmentItem> {
    const form = new FormData();
    form.append('file', file);
    return firstValueFrom(
      this.http.post<AttachmentItem>(`${REQUESTS_URL}/${id}/attachments`, form),
    );
  }

  /** As a Blob: the API needs the token, which a plain link can't send. */
  downloadAttachment(id: string, attachmentId: string): Promise<Blob> {
    return firstValueFrom(
      this.http.get(`${REQUESTS_URL}/${id}/attachments/${attachmentId}`, { responseType: 'blob' }),
    );
  }

  deleteAttachment(id: string, attachmentId: string): Promise<void> {
    return firstValueFrom(
      this.http.delete<void>(`${REQUESTS_URL}/${id}/attachments/${attachmentId}`),
    );
  }

  cancel(id: string): Promise<RequestDetails> {
    return firstValueFrom(this.http.post<RequestDetails>(`${REQUESTS_URL}/${id}/cancel`, null));
  }
}
