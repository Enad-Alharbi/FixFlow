import { Component, inject, signal } from '@angular/core';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  IconArrowLeft,
  IconArrowRight,
  IconCheck,
  IconSearch,
  IconTool,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { Button, ButtonVariant } from '../../../shared/ui/button/button';
import { Confirm } from '../../../shared/ui/dialog/dialog';
import { EmptyState } from '../../../shared/ui/empty-state/empty-state';
import { Field, FieldInput } from '../../../shared/ui/field/field';
import { Pagination } from '../../../shared/ui/pagination/pagination';
import { StateBadge } from '../../../shared/ui/state-badge/state-badge';
import { SortHeader, Table } from '../../../shared/ui/table/table';
import { Toasts } from '../../../shared/ui/toast/toast';
import { PasswordChecklist } from '../../../shared/ui/password-checklist/password-checklist';
import { Priority, PriorityIndicator } from '../../../shared/ui/priority/priority';
import { RequestStatus, StatusBadge } from '../../../shared/ui/status-badge/status-badge';
import { RequestListItem } from '../../requests/requests.api';
import { WorkTag } from '../../requests/work-tag';

/**
 * Development-only page (/dev/style-guide) that renders every token and primitive.
 * Every new primitive is added here (CLAUDE.md §15.2). Not routed in production builds (see app.routes.ts).
 */
@Component({
  selector: 'app-style-guide',
  imports: [
    TranslocoDirective,
    TablerIconComponent,
    Button,
    StatusBadge,
    PriorityIndicator,
    Field,
    FieldInput,
    PasswordChecklist,
    EmptyState,
    Table,
    SortHeader,
    Pagination,
    StateBadge,
    WorkTag,
  ],
  templateUrl: './style-guide.html',
  styleUrl: './style-guide.scss',
})
export class StyleGuide {
  protected readonly colors = [
    'color-page',
    'color-surface',
    'color-text',
    'color-text-muted',
    'color-border',
    'color-accent',
    'color-highlight',
    'color-danger',
    'color-chrome-platform',
    'color-platform-tag',
  ];
  protected readonly statuses: RequestStatus[] = [
    'submitted',
    'assigned',
    'inProgress',
    'resolved',
    'closed',
    'rejected',
    'cancelled',
  ];
  protected readonly priorities: Priority[] = ['low', 'medium', 'high', 'critical'];
  // Sample data in both scripts: the tag must hold a long Arabic path as well as an English one.
  protected readonly sampleRequest: RequestListItem = {
    id: 'sample',
    number: 123,
    title: 'Air conditioner not cooling / المكيف لا يبرد',
    status: 'Assigned',
    suggestedPriority: 'Medium',
    priority: 'High',
    categoryName: 'Air conditioning',
    locationPath: ['Main building', 'الطابق 2', 'Room 204'],
    requester: { id: 'r', displayName: 'Rita Hayes', removed: false },
    technician: { id: 't', displayName: 'خالد الحربي', removed: false },
    createdAt: '2026-11-24T05:12:00Z',
    updatedAt: '2026-11-24T05:41:00Z',
  };
  protected readonly typeScale = ['4xl', '3xl', '2xl', 'xl', 'lg', 'md', 'sm', 'xs'];
  protected readonly spacing = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];
  protected readonly variants: ButtonVariant[] = ['primary', 'secondary', 'ghost', 'danger'];
  protected readonly samplePassword = signal('');
  protected readonly tableSort = signal('room');
  protected readonly samplePage = signal(1);
  private readonly confirm = inject(Confirm);
  private readonly toasts = inject(Toasts);
  private readonly transloco = inject(TranslocoService);

  protected async openConfirm(): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.transloco.translate('dev.dialogTitle'),
      message: this.transloco.translate('dev.dialogMessage'),
      confirm: this.transloco.translate('dev.variant.danger'),
      danger: true,
    });
    if (ok) this.showToast();
  }

  protected showToast(): void {
    this.toasts.show('dev.toastMessage');
  }
  protected readonly icons = {
    back: IconArrowLeft,
    next: IconArrowRight,
    tool: IconTool,
    search: IconSearch,
    check: IconCheck,
  };
}
