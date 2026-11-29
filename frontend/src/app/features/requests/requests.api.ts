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
  createdAt: string;
  updatedAt: string;
}

/** What the caller may do now, decided by the server (D26). */
export type RequestAction = 'edit' | 'triage' | 'cancel';

export interface RequestDetails extends RequestListItem {
  description: string;
  categoryId: string;
  locationId: string | null;
  rowVersion: string;
  actions: RequestAction[];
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

  cancel(id: string): Promise<RequestDetails> {
    return firstValueFrom(this.http.post<RequestDetails>(`${REQUESTS_URL}/${id}/cancel`, null));
  }
}
