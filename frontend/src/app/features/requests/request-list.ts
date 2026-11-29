import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  IconClipboardText,
  IconPlus,
  IconSearch,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { debounceTime } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { ApiErrors } from '../../core/http/api-error';
import { Button } from '../../shared/ui/button/button';
import { EmptyState } from '../../shared/ui/empty-state/empty-state';
import { Field, FieldInput } from '../../shared/ui/field/field';
import { Pagination } from '../../shared/ui/pagination/pagination';
import type { Paged } from '../platform/tenants/tenants.api';
import { API_STATUSES, ApiRequestStatus, REQUESTS_URL, RequestListItem } from './requests.api';
import { WorkTag } from './work-tag';

/** '' = everything; 'open' = not finished yet. */
type StatusFilter = '' | 'open' | ApiRequestStatus;
const STATUS_PARAM: Record<string, ApiRequestStatus[] | undefined> = {
  '': undefined,
  open: ['Submitted', 'Assigned', 'InProgress', 'Resolved'],
  ...Object.fromEntries(API_STATUSES.map((s) => [s, [s]])),
};

/**
 * Requests: a Requester's own, or all of the tenant's for a Supervisor (the API decides, requirements §4). A stack
 * of Work tags, newest first. Filters live in the URL (?search=&status=&page=) like the tenant list.
 */
@Component({
  selector: 'app-request-list',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    TranslocoDirective,
    TablerIconComponent,
    Button,
    EmptyState,
    Field,
    FieldInput,
    Pagination,
    WorkTag,
  ],
  templateUrl: './request-list.html',
  styleUrl: './request-list.scss',
})
export class RequestList {
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  protected readonly apiErrors = inject(ApiErrors);

  // Query params, bound by the router (withComponentInputBinding).
  readonly search = input<string>();
  readonly status = input<string>();
  readonly page = input<string>();

  protected readonly isSupervisor = computed(() => this.auth.user()?.role === 'Supervisor');
  /** Technicians work on requests; they don't file them (D2). */
  protected readonly canReport = computed(() =>
    ['Requester', 'Supervisor'].includes(this.auth.user()?.role ?? ''),
  );

  protected readonly statusFilter = computed<StatusFilter>(() =>
    (this.status() ?? '') in STATUS_PARAM ? (this.status() as StatusFilter) : '',
  );
  protected readonly statusOptions = Object.keys(STATUS_PARAM) as StatusFilter[];

  protected readonly requests = httpResource<Paged<RequestListItem>>(() => ({
    url: REQUESTS_URL,
    params: {
      ...(this.search() ? { search: this.search()! } : {}),
      ...(STATUS_PARAM[this.statusFilter()] ? { status: STATUS_PARAM[this.statusFilter()]! } : {}),
      page: this.page() ?? '1',
      pageSize: '20',
    },
  }));

  protected readonly searchBox = new FormControl('', { nonNullable: true });
  protected readonly skeletons = [1, 2, 3];
  protected readonly filtered = computed(() => !!this.search() || this.statusFilter() !== '');
  protected readonly icons = { add: IconPlus, search: IconSearch, empty: IconClipboardText };

  constructor() {
    effect(() => this.searchBox.setValue(this.search() ?? '', { emitEvent: false }));
    this.searchBox.valueChanges
      .pipe(debounceTime(300), takeUntilDestroyed())
      .subscribe((search) => this.navigate({ search: search.trim() || null, page: null }));
  }

  protected optionKey(option: StatusFilter): string {
    if (option === '') return 'requests.filter.all';
    if (option === 'open') return 'requests.filter.open';
    return 'status.' + option.charAt(0).toLowerCase() + option.slice(1);
  }

  protected setStatus(status: string): void {
    this.navigate({ status: status || null, page: null });
  }

  protected setPage(page: number): void {
    this.navigate({ page: page > 1 ? page : null });
  }

  /** Merges into the current query string; null removes a parameter. */
  private navigate(queryParams: Record<string, string | number | null>): void {
    void this.router.navigate([], { queryParams, queryParamsHandling: 'merge' });
  }
}
