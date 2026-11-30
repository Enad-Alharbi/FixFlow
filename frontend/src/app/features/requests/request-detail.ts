import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  IconAlertTriangle,
  IconArrowLeft,
  IconBan,
  IconPencil,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { AuthService } from '../../core/auth/auth.service';
import { ApiErrors } from '../../core/http/api-error';
import { LocalDatePipe } from '../../core/i18n/local-date.pipe';
import { Button } from '../../shared/ui/button/button';
import { Confirm } from '../../shared/ui/dialog/dialog';
import { StatusBadge } from '../../shared/ui/status-badge/status-badge';
import { Toasts } from '../../shared/ui/toast/toast';
import { AssignPanel } from './assign-panel';
import { AttachmentsPanel } from './attachments-panel';
import { Conversation } from './conversation';
import { MovePanel, PANEL_MOVES } from './move-panel';
import { RatingPanel } from './rating-panel';
import { RequestForm } from './request-form';
import {
  REQUESTS_URL,
  RequestAction,
  RequestDetails,
  RequestMove,
  RequestsApi,
  requestNumber,
  statusKey,
} from './requests.api';
import { WorkTag } from './work-tag';

/** The first of these in the caller's actions picks the hint under "What you can do". */
const HINTS: [RequestAction, string][] = [
  ['edit', 'owner'],
  ['start', 'start'],
  ['resolve', 'resolve'],
  ['confirm', 'confirm'],
  ['rate', 'rate'],
  ['close', 'close'],
  ['triage', 'triage'],
];

/**
 * One request: the Work tag with its progress rail, the description, and what the caller may do now. The buttons
 * come from the server's `actions` (D26), so the page never re-implements who may do what.
 */
@Component({
  selector: 'app-request-detail',
  imports: [
    RouterLink,
    TranslocoDirective,
    TablerIconComponent,
    LocalDatePipe,
    Button,
    StatusBadge,
    AssignPanel,
    AttachmentsPanel,
    Conversation,
    MovePanel,
    RatingPanel,
    RequestForm,
    WorkTag,
  ],
  templateUrl: './request-detail.html',
  styleUrl: './request-detail.scss',
})
export class RequestDetail {
  private readonly api = inject(RequestsApi);
  private readonly auth = inject(AuthService);
  private readonly confirm = inject(Confirm);
  private readonly toasts = inject(Toasts);
  private readonly transloco = inject(TranslocoService);
  protected readonly apiErrors = inject(ApiErrors);

  /** Route parameter (withComponentInputBinding). */
  readonly id = input.required<string>();

  protected readonly request = httpResource<RequestDetails>(() => `${REQUESTS_URL}/${this.id()}`);
  protected readonly editing = signal(false);
  protected readonly cancelling = signal(false);
  protected readonly error = signal<unknown>(null);

  /** The list's own title, as the list page names it per role. */
  protected readonly backKey = computed(() => {
    const role = this.auth.user()?.role;
    if (role === 'Supervisor') return 'requests.title';
    return role === 'Technician' ? 'requests.myWork' : 'requests.myTitle';
  });
  protected readonly actions = computed(() => this.request.value()?.actions ?? []);
  protected readonly canChange = computed(
    () => this.actions().includes('edit') || this.actions().includes('triage'),
  );
  protected readonly hasMoves = computed(() => PANEL_MOVES.some((m) => this.actions().includes(m)));
  protected readonly hintKey = computed(() => {
    const hint = HINTS.find(([action]) => this.actions().includes(action));
    return `requests.next.${hint ? hint[1] : 'nothing'}`;
  });
  protected readonly statusKey = statusKey;
  protected readonly icons = {
    back: IconArrowLeft,
    edit: IconPencil,
    cancel: IconBan,
    alert: IconAlertTriangle,
  };

  protected saved(request: RequestDetails): void {
    this.request.set(request);
    this.editing.set(false);
    this.toasts.show('requests.saved');
  }

  protected assigned(request: RequestDetails): void {
    this.request.set(request);
    this.toasts.show('requests.assign.done', { name: request.technician?.displayName ?? '' });
  }

  protected moved({ request, move }: { request: RequestDetails; move: RequestMove }): void {
    this.request.set(request);
    this.toasts.show(`requests.moves.${move}.done`, { number: requestNumber(request.number) });
  }

  protected rated(request: RequestDetails): void {
    this.request.set(request);
    this.toasts.show('requests.rating.done');
  }

  protected async cancel(request: RequestDetails): Promise<void> {
    const number = requestNumber(request.number);
    const ok = await this.confirm.ask({
      title: this.transloco.translate('requests.cancelConfirm.title', { number }),
      message: this.transloco.translate('requests.cancelConfirm.message'),
      confirm: this.transloco.translate('requests.cancelRequest'),
      dismiss: this.transloco.translate('requests.keepRequest'),
      danger: true,
    });
    if (!ok) return;

    this.cancelling.set(true);
    this.error.set(null);
    try {
      this.request.set(await this.api.cancel(request.id));
      this.toasts.show('requests.cancelled', { number });
    } catch (error) {
      this.error.set(error);
      this.request.reload(); // e.g. a Supervisor changed it meanwhile: show the current state
    } finally {
      this.cancelling.set(false);
    }
  }
}
