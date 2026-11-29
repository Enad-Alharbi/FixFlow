import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { IconChevronRight, IconMapPin, TablerIconComponent } from '@tabler/icons-angular';
import { LocalDatePipe } from '../../core/i18n/local-date.pipe';
import { PriorityIndicator } from '../../shared/ui/priority/priority';
import { StatusBadge } from '../../shared/ui/status-badge/status-badge';
import { RequestListItem, priorityKey, requestNumber, statusKey } from './requests.api';

let nextId = 0;

/**
 * The Work tag (design-direction.md, chosen concept D): a chamfered hang tag with a punched hole, the status band on
 * top, then number, title, place and the key fields. The list shows a stack of these; the details page adds the
 * progress rail.
 */
@Component({
  selector: 'app-work-tag',
  imports: [
    RouterLink,
    TranslocoDirective,
    TablerIconComponent,
    LocalDatePipe,
    PriorityIndicator,
    StatusBadge,
  ],
  templateUrl: './work-tag.html',
  styleUrl: './work-tag.scss',
})
export class WorkTag {
  readonly request = input.required<RequestListItem>();
  /** Where the title links to (the details page); null = plain text. */
  readonly link = input<string | null>(null);
  /** A Requester's own list doesn't need "Reported by: you" on every tag. */
  readonly showRequester = input(true);

  protected readonly titleId = `work-tag-${++nextId}`;
  protected readonly status = computed(() => statusKey(this.request().status));
  protected readonly number = computed(() => requestNumber(this.request().number));
  protected readonly priority = computed(() =>
    priorityKey(this.request().priority ?? this.request().suggestedPriority),
  );
  protected readonly icons = { place: IconMapPin, sep: IconChevronRight };
}
